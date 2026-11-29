"""Offline tests for v0.25 server code: model_compare (#8), band_table_refresh (#6) and qa_checks (#19).

The bridge is replaced by a function answering the read actions from canned data, so no Civil 3D is needed.
    python tests/model_compare_test.py
"""

import sys
import unittest
from pathlib import Path
from unittest.mock import patch
from uuid import uuid4

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "server"))
import model_compare  # noqa: E402
import qa  # noqa: E402
import sewergems  # noqa: E402

TARGET = {"session_id": str(uuid4()), "drawing_id": str(uuid4())}
SRC = "SewerGEMS: model.xlsx"


def sewer_model():
    """MH-3 -> MH-2 -> MH-1 -> OF-1, 200 mm, 1 % falls."""
    nodes = {
        "OF-1": {"label": "OF-1", "kind": "outfall", "x": 0.0, "y": 0.0, "ground": 10.0, "invert": 8.0, "diameter_mm": None},
        "MH-1": {"label": "MH-1", "kind": "manhole", "x": 30.0, "y": 0.0, "ground": 10.5, "invert": 8.3, "diameter_mm": None},
        "MH-2": {"label": "MH-2", "kind": "manhole", "x": 60.0, "y": 0.0, "ground": 11.0, "invert": 8.6, "diameter_mm": None},
        "MH-3": {"label": "MH-3", "kind": "manhole", "x": 90.0, "y": 0.0, "ground": 11.5, "invert": 8.9, "diameter_mm": None},
    }
    pipes = [
        {"label": "CO-1", "start": "MH-1", "stop": "OF-1", "inv_start": 8.3, "inv_stop": 8.0, "diameter_mm": 200.0,
         "material": "PVC", "length": 30.0, "slope_permille": 10.0},
        {"label": "CO-2", "start": "MH-2", "stop": "MH-1", "inv_start": 8.6, "inv_stop": 8.3, "diameter_mm": 200.0,
         "material": "PVC", "length": 30.0, "slope_permille": 10.0},
        {"label": "CO-3", "start": "MH-3", "stop": "MH-2", "inv_start": 8.9, "inv_stop": 8.6, "diameter_mm": 200.0,
         "material": "PVC", "length": 30.0, "slope_permille": 10.0},
    ]
    return {"source": r"C:\models\model.xlsx", "nodes": nodes, "pipes": pipes}


def sewer_drawing(model, tagged=True):
    """The drawing as a fresh import builds it: structures named like the nodes, pipes 'P <upstream>'."""
    structures, pipes, tags = [], [], {}
    handle = {}
    for i, (label, n) in enumerate(model["nodes"].items()):
        h = f"S{i}"
        handle[label] = h
        structures.append({"name": label, "handle": h, "location": [n["x"], n["y"], n["ground"]],
                           "rimElevation": n["ground"], "sumpElevation": n["invert"], "connectedPipes": 1})
        tags[h] = label
    for i, p in enumerate(model["pipes"]):
        a, b = model["nodes"][p["start"]], model["nodes"][p["stop"]]
        h = f"P{i}"
        pipes.append({"name": f"P {p['start']}", "handle": h, "innerDiameterOrWidth": 0.2, "partFamily": "PVC Pipe",
                      "start": [a["x"], a["y"], p["inv_start"] + 0.1], "end": [b["x"], b["y"], p["inv_stop"] + 0.1],
                      "startStructure": handle[p["start"]], "endStructure": handle[p["stop"]], "flowDirection": "StartToEnd"})
        tags[h] = p["label"]
    return {"structures": structures, "pipes": pipes, "tags": tags if tagged else {}}


def bridge(drawing, extra=None):
    def call(method, params=None, timeout=None):
        params = params or {}
        if method == "get_drawing_info":
            return {"target": TARGET, "civilDrawingUnits": "Meters"}
        if method == "list_structures":
            return {"structures": drawing["structures"], "truncated": False}
        if method == "list_pipes":
            return {"pipes": drawing["pipes"], "truncated": False}
        if method == "get_source_tags":
            wanted = set(params.get("handles") or [])
            rows = [{"handle": h, "sourceId": sid, "source": SRC} for h, sid in drawing["tags"].items()
                    if (not wanted or h in wanted) and params.get("source", "") in SRC]
            return {"objects": rows}
        if extra and method in extra:
            return extra[method](params)
        raise AssertionError(f"unexpected bridge call {method}")
    return call


class ModelCompareSewerTest(unittest.TestCase):
    def run_compare(self, model, drawing, **params):
        with patch.object(model_compare.sewergems, "read", return_value=model), \
             patch.object(model_compare, "call", bridge(drawing)):
            return model_compare.compare({"model": "sewergems", "path": "x.xlsx", "target": TARGET, **params})

    def test_fresh_import_is_identical(self):
        model = sewer_model()
        out = self.run_compare(model, sewer_drawing(model))
        self.assertTrue(out["identical"], out["differences"])
        self.assertEqual(out["matched"], {"byTag": 7, "byName": 0})

    def test_foreign_tag_cannot_match_by_name_or_source_prefix(self):
        model = sewer_model()
        drawing = sewer_drawing(model)
        base = bridge(drawing)
        def lookup(method, params):
            reply = base(method, params)
            if method == "get_source_tags":
                for row in reply["objects"]:
                    row["source"] = SRC.upper() if row["handle"] != "S0" else SRC + ".backup"
            return reply
        with patch.object(model_compare.sewergems, "read", return_value=model), patch.object(model_compare, "call", lookup):
            out = model_compare.compare({"model": "sewergems", "target": TARGET})
        self.assertFalse(out["identical"])
        self.assertEqual(out["matched"], {"byTag": 6, "byName": 0})
        self.assertEqual(out["onlyInDrawing"][0]["source"], SRC + ".backup")
        self.assertEqual(out["onlyInModel"][0]["id"], "OF-1")

    def test_edits_in_the_drawing_are_reported(self):
        model = sewer_model()
        drawing = sewer_drawing(model)
        drawing["structures"][2]["sumpElevation"] = 8.75          # MH-2 sump raised 0.15 m
        drawing["pipes"][1]["start"][2] += 0.05                   # CO-2 upstream invert +0.05
        drawing["pipes"][2]["innerDiameterOrWidth"] = 0.25        # CO-3 resized to 250
        drawing["structures"][1]["location"] = [30.5, 0.0, 10.5]  # MH-1 moved 0.5 m
        out = self.run_compare(model, drawing)
        fields = {(d["id"], d["field"]) for d in out["differences"]}
        self.assertIn(("MH-2", "sump"), fields)
        self.assertIn(("CO-2", "invertUp"), fields)
        self.assertIn(("CO-3", "diameterMm"), fields)
        self.assertIn(("MH-1", "position"), fields)
        self.assertFalse(out["identical"])
        sump = next(d for d in out["differences"] if d["field"] == "sump")
        self.assertAlmostEqual(sump["delta"], 0.15, places=3)

    def test_unavailable_native_measurements_are_reported(self):
        model = sewer_model()
        drawing = sewer_drawing(model)
        drawing["structures"][0]["location"] = None
        drawing["structures"][0]["rimElevation"] = "NaN"
        drawing["pipes"][1]["start"][0] = "Infinity"
        drawing["pipes"][0]["innerDiameterOrWidth"] = None
        out = self.run_compare(model, drawing)
        self.assertFalse(out["identical"])
        self.assertEqual({d["field"] for d in out["differences"]}, {"position", "diameterMm", "rim", "invertUp", "length2d"})

    def test_missing_extra_and_reversed_parts(self):
        model = sewer_model()
        drawing = sewer_drawing(model)
        del drawing["pipes"][2]                                   # CO-3 erased in the drawing
        drawing["pipes"].append({"name": "P extra", "handle": "PX", "innerDiameterOrWidth": 0.2,
                                 "start": [0, 5, 9], "end": [10, 5, 9], "startStructure": None, "endStructure": None})
        p = drawing["pipes"][0]                                   # CO-1 drawn the wrong way round
        p["start"], p["end"] = p["end"], p["start"]
        p["startStructure"], p["endStructure"] = p["endStructure"], p["startStructure"]
        out = self.run_compare(model, drawing)
        self.assertEqual([r["id"] for r in out["onlyInModel"]], ["CO-3"])
        self.assertEqual([r["handle"] for r in out["onlyInDrawing"]], ["PX"])
        direction = [d for d in out["differences"] if d["field"] == "direction"]
        self.assertEqual([d["id"] for d in direction], ["CO-1"])
        self.assertEqual(direction[0]["drawing"], "OF-1 -> MH-1")
        # after accounting for the direction the levels still match: no invert difference for CO-1
        self.assertFalse([d for d in out["differences"] if d["id"] == "CO-1" and d["field"].startswith("invert")])

    def test_untagged_parts_match_by_name(self):
        model = sewer_model()
        out = self.run_compare(model, sewer_drawing(model, tagged=False))
        self.assertTrue(out["identical"], out)
        self.assertEqual(out["matched"], {"byTag": 0, "byName": 7})

    def test_tolerances_are_validated(self):
        with self.assertRaisesRegex(ValueError, "Unknown tolerance"):
            model_compare._tolerances({"tolerances": {"slope": 1}})
        with self.assertRaisesRegex(ValueError, "non-negative"):
            model_compare._tolerances({"tolerances": {"level": -1}})
        with self.assertRaisesRegex(ValueError, "non-negative number"):
            model_compare._tolerances({"tolerances": {"level": 10**400}})
        with self.assertRaisesRegex(ValueError, "must be an object"):
            model_compare._tolerances({"tolerances": []})
        with self.assertRaisesRegex(ValueError, "model_compare needs model"):
            model_compare.compare({"model": "swmm"})

    def test_reads_hydraulic_direction_and_rejects_wrong_units(self):
        model = sewer_model()
        drawing = sewer_drawing(model)
        drawing["pipes"][0]["flowDirection"] = "EndToStart"
        out = self.run_compare(model, drawing)
        self.assertEqual([(d["field"], d["drawing"]) for d in out["differences"]], [("flowDirection", "EndToStart")])
        with patch.object(model_compare, "call", return_value={"civilDrawingUnits": "Feet"}) as invoke:
            with self.assertRaisesRegex(ValueError, "metres"):
                model_compare.compare({"model": "sewergems", "target": TARGET})
            invoke.assert_called_once_with("get_drawing_info", {"target": TARGET})


class ModelCompareWaterTest(unittest.TestCase):
    def test_pieces_are_summed_and_descriptions_checked(self):
        model = {"source": r"C:\w\water.xlsx", "duplicates": [],
                 "nodes": {"J-1": {"kind": "junction", "x": 0.0, "y": 0.0, "ground": 10.0},
                           "J-2": {"kind": "junction", "x": 100.0, "y": 0.0, "ground": 10.0},
                           "PRV-1": {"kind": "prv", "x": 200.0, "y": 0.0, "ground": 10.0}},
                 "pipes": [{"label": "P-1", "start": "J-1", "stop": "J-2", "material": "PVC", "diameter_mm": 99.4, "length": 100.0},
                           {"label": "P-2", "start": "J-2", "stop": "PRV-1", "material": "PVC", "diameter_mm": 99.4, "length": 100.0}]}
        dpipes = [
            {"name": "P-1.1", "handle": "A1", "length2d": 60.0, "start": [0, 0, 8.9], "end": [60, 0, 8.9],
             "objectDescription": "PVC Ø110 L=100m", "minCover": 1.0},
            {"name": "P-1.2", "handle": "A2", "length2d": 40.0, "start": [60, 0, 8.9], "end": [100, 0, 8.9],
             "objectDescription": "PVC Ø110 L=100m", "minCover": 1.0},
            {"name": "P-2", "handle": "B1", "length2d": 100.0, "start": [100, 0, 8.9], "end": [200, 0, 8.9],
             "objectDescription": "DI Ø150 L=100m", "minCover": 0.6},
            {"name": "S-1", "handle": "C1", "length2d": 5.0, "start": [50, 0, 8.9], "end": [50, 5, 8.9],
             "objectDescription": "PVC Ø63 SERVICE"},
        ]
        valves = []
        tags = {"A1": "P-1.1", "A2": "P-1.2", "B1": "P-2", "C1": "S-1"}

        def call(method, params=None, timeout=None):
            if method == "get_drawing_info":
                return {"target": TARGET, "civilDrawingUnits": "Meters"}
            if method == "list_pressure_pipes":
                return {"pipes": dpipes, "truncated": False}
            if method == "list_pressure_networks":
                return {"pressureNetworks": [{"name": "Water", "referenceSurface": "EG"}]}
            if method == "list_pressure_appurtenances":
                return {"appurtenances": valves, "truncated": False}
            if method == "get_source_tags":
                return {"objects": [{"handle": h, "sourceId": v, "source": "WaterGEMS: water.xlsx"} for h, v in tags.items()]}
            raise AssertionError(method)

        with patch.object(model_compare.watergems, "read", return_value=model), patch.object(model_compare, "call", call):
            out = model_compare.compare({"model": "watergems", "path": "water.xlsx", "target": TARGET})
        fields = {(d["id"], d["field"]) for d in out["differences"]}
        self.assertNotIn(("P-1", "length2d"), fields)              # 60 + 40 = 100
        self.assertIn(("P-2", "material"), fields)
        self.assertIn(("P-2", "nominalMm"), fields)
        self.assertIn(("P-2", "minCover"), fields)
        self.assertEqual([r["id"] for r in out["onlyInModel"]], ["PRV-1"])
        self.assertEqual(out["onlyInDrawing"], [])                 # the service tap is not a model element
        valves.extend([{"name": "removed PRV", "handle": "V1", "objectDescription": "PRV"},
                       {"name": "GV-1", "handle": "V2", "objectDescription": "GATE VALVE DN100"}])
        tags.update({"C1": "OLD-MAIN", "V1": "OLD-PRV", "V2": "GV:P-2:1"})
        with patch.object(model_compare.watergems, "read", return_value=model), patch.object(model_compare, "call", call):
            out = model_compare.compare({"model": "watergems", "target": TARGET})
        self.assertEqual([r["id"] for r in out["onlyInDrawing"]], ["OLD-MAIN", "OLD-PRV"])
        dpipes[0].update(length2d=None, start=None, minCover=None)
        with patch.object(model_compare.watergems, "read", return_value=model), patch.object(model_compare, "call", call):
            out = model_compare.compare({"model": "watergems", "target": TARGET})
        self.assertTrue({"length2d", "pieceEnds", "minCover"} <=
                        {d["field"] for d in out["differences"] if d["id"] == "P-1"})
        model["duplicates"] = ["two junction rows disagree"]
        with patch.object(model_compare.watergems, "read", return_value=model), patch.object(model_compare, "call", call):
            with self.assertRaisesRegex(ValueError, "two junction rows disagree"):
                model_compare.compare({"model": "watergems", "target": TARGET})


    def test_fitting_trim_and_no_reference_surface(self):
        """Pipe ends stop short of the node at fittings; without a reference surface cover is not compared."""
        model = {"source": "w.xlsx", "duplicates": [],
                 "nodes": {"J-1": {"kind": "junction", "x": 0.0, "y": 0.0, "ground": 10.0},
                           "J-2": {"kind": "junction", "x": 100.0, "y": 0.0, "ground": 10.0}},
                 "pipes": [{"label": "P-1", "start": "J-1", "stop": "J-2", "material": "PVC", "diameter_mm": 99.4, "length": 103.0}]}
        dpipes = [{"name": "P-1", "handle": "A1", "length2d": 99.7, "start": [0.13, 0, 8.9], "end": [99.83, 0, 8.9],
                   "objectDescription": "PVC Ø110 L=103m", "minCover": 0}]

        def call(method, params=None, timeout=None):
            return {"get_drawing_info": {"target": TARGET, "civilDrawingUnits": "Meters"},
                    "list_pressure_pipes": {"pipes": dpipes, "truncated": False},
                    "list_pressure_networks": {"pressureNetworks": [{"name": "Water", "referenceSurface": None}]},
                    "list_pressure_appurtenances": {"appurtenances": [], "truncated": False},
                    "get_source_tags": {"objects": [{"handle": "A1", "sourceId": "P-1", "source": "WaterGEMS: w.xlsx"}]}}[method]

        with patch.object(model_compare.watergems, "read", return_value=model), patch.object(model_compare, "call", call):
            out = model_compare.compare({"model": "watergems", "path": "w.xlsx", "target": TARGET})
        self.assertTrue(out["identical"], out["differences"])   # 0.3 m short over 2 ends allowed; user length 103 not compared
        dpipes[0].update(end=[98.0, 0, 8.9], length2d=97.87)     # pipe shortened in the drawing: end 2 m off the node
        with patch.object(model_compare.watergems, "read", return_value=model), patch.object(model_compare, "call", call):
            out = model_compare.compare({"model": "watergems", "path": "w.xlsx", "target": TARGET})
        self.assertEqual(sorted(d["field"] for d in out["differences"]), ["endPosition", "length2d"])
        repeated = {**dpipes[0], "handle": "A2", "start": [50.0, 0.0, 8.9], "end": [99.85, 0.0, 8.9], "length2d": 49.85}
        dpipes[0].update(start=[0.15, 0.0, 8.9], end=[50.0, 0.0, 8.9], length2d=49.85)
        dpipes.append(repeated)

        def duplicate_call(method, params=None, timeout=None):
            if method == "get_source_tags":
                return {"objects": [{"handle": h, "sourceId": "P-1", "source": "WaterGEMS: w.xlsx"} for h in ("A1", "A2")]}
            return call(method, params, timeout)

        with patch.object(model_compare.watergems, "read", return_value=model), patch.object(model_compare, "call", duplicate_call):
            out = model_compare.compare({"model": "watergems", "path": "w.xlsx", "target": TARGET})
        self.assertFalse(out["identical"])
        self.assertEqual(out["duplicateTags"], [{"kind": "pipe", "id": "P-1", "handles": ["A1", "A2"]}])


class BandRefreshTest(unittest.TestCase):
    def test_reads_the_line_back_and_replaces_the_tagged_table(self):
        model = sewer_model()
        drawing = sewer_drawing(model)
        drawing["structures"][2]["rimElevation"] = 11.2           # MH-2 ground changed since the import
        view = {"name": "LINE1 - Profile", "handle": "V1", "alignment": "LINE1", "stationStart": 0.0,
                "extents": {"min": [100.0, 0.0, 0.0], "max": [190.0, 40.0, 0.0]}}
        edits = []

        def extra_tags(params):
            if params.get("source_id") == "LINE1":
                return {"objects": [{"handle": "T1", "source": "BAND TABLE: SEWER", "sourceId": "LINE1"},
                                    {"handle": "T2", "source": "band table: Sewer2", "sourceId": "LINE1"}]}
            raise AssertionError(params)

        extra = {
            "list_profile_views": lambda p: {"profileViews": [view]},
            "list_alignments": lambda p: {"alignments": [{"name": "LINE1", "startStation": 0.0, "endStation": 90.0}]},
            "alignment_station_to_point": lambda p: {"easting": p["station"], "northing": 0.0},
            "network_trace": lambda p: {"connected": True, "parts": [
                {"kind": "structure", "handle": "S3"}, {"kind": "pipe", "handle": "P2"},
                {"kind": "structure", "handle": "S2"}, {"kind": "pipe", "handle": "P1"},
                {"kind": "structure", "handle": "S1"}, {"kind": "pipe", "handle": "P0"},
                {"kind": "structure", "handle": "S0"}]},
            "edit": lambda p: edits.append(p) or {"applied": True},
        }
        base = bridge(drawing)

        def call(method, params=None, timeout=None):
            if method == "get_edit_status":
                if edits:
                    return {"state": "completed", "applied": True, "workflow": edits[0]["workflow"],
                            "result": {"applied": True}}
                return {"state": "unknown"}
            if method == "get_source_tags" and params.get("source_id"):
                return extra_tags(params)
            if method in extra:
                return extra[method](params or {})
            return base(method, params, timeout)

        params = {"line": "LINE1", "target": TARGET, "request_id": str(uuid4())}
        with patch.object(sewergems, "call", call):
            out = sewergems.band_refresh(params)
            replay = sewergems.band_refresh(params)
            with self.assertRaisesRegex(ValueError, "already identifies"):
                sewergems.band_refresh({**params, "profile_view": "different"})
        self.assertTrue(replay["replayed"] and replay["built"])
        self.assertEqual(len(edits), 1)
        self.assertTrue(out["built"])
        self.assertEqual(out["structures"], ["OF-1", "MH-1", "MH-2", "MH-3"])
        self.assertEqual(out["erased"], 1)                          # only the exact source, not 'Sewer2'
        self.assertEqual(out["oldTableFoundBy"], "tag")
        self.assertEqual([p["slopePermille"] for p in out["pipes"]], [10.0, 10.0, 10.0])
        ops = edits[0]["operations"]
        self.assertEqual(ops[2], {"op": "entity_erase", "handles": ["T1"]})
        items = [i for o in ops if o["op"] == "draw_annotations" for i in o["items"]]
        self.assertTrue(items and all(i["source"] == "band table: Sewer" and i["source_id"] == "LINE1" for i in items))
        self.assertIn("11.20", [i.get("text") for i in items])     # the new MH-2 ground level

    def test_legacy_window_preserves_other_geometry_and_foreign_tags(self):
        view = {"name": "LINE1 - Profile", "alignment": "LINE1", "stationStart": 0.0,
                "extents": {"min": [0, 100, 0], "max": [10, 150, 0]}}
        params = {"line": "LINE1", "target": TARGET, "request_id": str(uuid4())}
        plan = {"line": {"nodes": [], "pipes": []}, "nodes": {}, "ends": {"upstream": "U", "downstream": "D"},
                "alignment": {"startStation": 0.0}}
        edits = []
        def call(method, args, **kwargs):
            if method == "get_edit_status":
                return {"state": "unknown"}
            if method == "get_drawing_info":
                return {"civilDrawingUnits": "Meters"}
            if method == "list_profile_views":
                return {"profileViews": [view]}
            if method == "get_source_tags":
                if "handles" in args:
                    self.assertEqual(args["handles"], ["LEGACY", "FOREIGN"])
                    return {"objects": [{"handle": "FOREIGN"}]}
                return {"objects": []}
            if method == "list_entities":
                if args["layer"] == sewergems.TEXT_LAYER:
                    return {"entities": []}
                x, y, _, _ = args["window"]
                line = {"type": "LINE", "geometry": {"start": [x+1, y+1], "end": [x+2, y+2]}}
                return {"entities": [{**line, "handle": h} for h in ("LEGACY", "FOREIGN")] + [
                    {"type": "CIRCLE", "handle": "OTHER"},
                    {"type": "LINE", "handle": "CROSS", "geometry": {"start": [x-3, y+1], "end": [x+1, y+1]}}]}
            if method == "edit":
                edits.append(args)
                return {"applied": True}
            raise AssertionError(method)
        with patch.object(sewergems, "call", call), patch.object(sewergems, "band_line_from_drawing", return_value=plan), \
             patch.object(sewergems, "band_table", return_value=[]):
            with self.assertRaisesRegex(ValueError, "1 untagged"):
                sewergems.band_refresh(params)
            self.assertEqual(edits, [])
            out = sewergems.band_refresh({**params, "erase_untagged": True})
            self.assertEqual(out["erased"], 1)
            self.assertEqual(edits[0]["operations"][-1]["handles"], ["LEGACY"])
            view["alignment"] = "OTHER"
            with self.assertRaisesRegex(ValueError, "does not belong"):
                sewergems.band_refresh(params)
            with self.assertRaisesRegex(ValueError, "nonempty text"):
                sewergems.band_refresh({**params, "network": False})

    def test_incomplete_network_or_wrong_units_cannot_plan_an_edit(self):
        base = {"list_alignments": {"alignments": [{"name": "L", "startStation": 0, "endStation": 10}]},
                "alignment_station_to_point": {"easting": 0, "northing": 0}}
        for action in ("list_pipes", "list_structures"):
            answers = {**base, "list_structures": {"structures": []}, "list_pipes": {"pipes": []}}
            answers[action]["truncated"] = True
            with self.subTest(action=action), patch.object(sewergems, "call", lambda method, args: answers[method]):
                with self.assertRaisesRegex(ValueError, "truncated"):
                    sewergems.band_line_from_drawing(TARGET, "L", "N", "L")
        with patch.object(sewergems, "call", return_value={"civilDrawingUnits": "Feet"}) as invoke:
            with self.assertRaisesRegex(ValueError, "metres"):
                sewergems.band_refresh({"target": TARGET, "request_id": str(uuid4()), "line": "L", "dry_run": True})
            invoke.assert_called_once_with("get_drawing_info", {"target": TARGET})

    def test_import_tags_its_band_tables(self):
        nodes = {"0": {"x": 0, "y": 0, "ground": 3, "invert": 1}, "1": {"x": 10, "y": 0, "ground": 3, "invert": 1.1}}
        line = {"name": "LINE1", "nodes": ["0", "1"],
                "pipes": [{"inv_start": 1.1, "inv_stop": 1.0, "nominal_mm": 200, "material": "PVC", "slope_permille": 10}]}
        view = {"handle": "V", "stationStart": 0, "extents": {"min": [0, 0, 0], "max": [10, 10, 0]}}
        ops = sewergems._finish_ops([0, 0], [line], nodes, {"LINE1 - Profile": view}, 30, True, "Sewer", "import x")
        items = [i for o in ops if o["op"] == "draw_annotations" for i in o["items"]]
        self.assertTrue(items and all(i["source_id"] == "LINE1" and i["run"] == "import x" for i in items))

    def test_truncated_tag_lookup_does_not_submit_an_edit(self):
        view = {"name": "LINE1 - Profile", "handle": "V1", "alignment": "LINE1", "stationStart": 0.0,
                "extents": {"min": [0, 0, 0], "max": [10, 10, 0]}}
        answers = {"get_drawing_info": {"civilDrawingUnits": "Meters"}, "get_edit_status": {"state": "unknown"}, "list_profile_views": {"profileViews": [view]},
                   "get_source_tags": {"truncated": True, "objects": [{"handle": "T1", "source": "band table: Sewer"}]}}
        data = {"line": {}, "nodes": {}, "alignment": {"startStation": 0.0}}
        with patch.object(sewergems, "call", lambda method, params: answers[method]), \
             patch.object(sewergems, "band_line_from_drawing", return_value=data), \
             patch.object(sewergems, "band_table", return_value=[]):
            with self.assertRaisesRegex(ValueError, "lookup was truncated"):
                sewergems.band_refresh({"line": "LINE1", "target": TARGET, "request_id": str(uuid4())})


class QaChecksTest(unittest.TestCase):
    def test_reports_each_check(self):
        answers = {
            "count_entities": {"total": 3, "groups": [{"key": "LINE", "count": 3}]},
            "list_entities": {"entities": [{"handle": "E1", "type": "LINE"}]},
            "list_unused": {"total": 2, "unused": {"layers": ["OLD"], "blocks": ["X"]}, "note": "n"},
            "list_pipe_networks": {"pipeNetworks": [{"name": "Sewer"}]},
            "list_structures": {"structures": [{"name": "MH-9", "handle": "S9", "connectedPipes": 0},
                                               {"name": "MH-1", "handle": "S1", "connectedPipes": 2}]},
            "list_pipes": {"pipes": [{"name": "P 1", "handle": "P1", "startStructure": "S1", "endStructure": None}]},
            "list_surfaces": {"surfaces": [{"name": "EG", "handle": "G", "outOfDate": True}]},
            "list_corridors": {"corridors": [{"name": "C", "handle": "C1", "outOfDate": False}]},
        }
        with patch.object(qa, "call", lambda m, p=None, timeout=None: answers[m]):
            out = qa.qa_checks({"target": TARGET})
        self.assertEqual(out["findings"], {"layer_0": 3, "unused": 2, "lonely_structures": 1, "open_pipe_ends": 1, "out_of_date": 1})
        self.assertEqual(out["checks"]["open_pipe_ends"]["pipes"][0]["freeEnds"], ["end"])
        with self.assertRaisesRegex(ValueError, "Unknown check"):
            qa.qa_checks({"checks": ["layer0"]})
        with self.assertRaisesRegex(ValueError, "must be a list"):
            qa.qa_checks({"checks": ""})
        with patch.object(qa, "call") as invoke:
            self.assertEqual(qa.qa_checks({"target": TARGET, "checks": []})["findings"], {})
            invoke.assert_not_called()
        answers["list_pipes"]["truncated"] = True
        answers["list_structures"]["truncated"] = True
        with patch.object(qa, "call", lambda m, p=None, timeout=None: answers[m]):
            out = qa.qa_checks({"target": TARGET, "checks": ["lonely_structures", "open_pipe_ends"]})
        for result in out["checks"].values():
            self.assertTrue(result["countIsLowerBound"])
            self.assertEqual(result["incompleteNetworks"], ["Sewer"])


if __name__ == "__main__":
    result = unittest.main(exit=False, verbosity=1).result
    print("ALL OK" if result.wasSuccessful() else "FAILED")
    sys.exit(0 if result.wasSuccessful() else 1)
