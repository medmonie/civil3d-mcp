"""Live test of 0.32 (run_v032.bat): COGO points in bulk (cogo_points_edit, points_renumber, cogo_points_add number / style /
layer / group, richer list_cogo_points), point_group_set, description key parameters / delete / order, udp_set lookup,
surface_tin_edit bulk adds / elevations / set_inside, corridor_rebuild all, get_surface_volume polygon, sample_surface
slope, parts_set, network_cover_check, attribute_set by block, layer_set / object_set with names.

Run it in a NEW unsaved METRIC drawing (DrawingN from the metric template, after MCPALLOW). It builds its own fixture
and saves nothing. Output: tests\\results\\v032.txt.
"""
import json
import time
import re
import sys
import uuid
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "server"))
from bridge_client import EDIT_TIMEOUT, call  # noqa: E402

RESULTS: dict[str, str] = {}
INFO = call("get_drawing_info", {})
TARGET = INFO.get("target")
name = INFO["name"]
if (INFO["path"] != name or not name.lower().startswith("drawing") or INFO["modelSpaceEntityCount"] != 0
        or any(INFO["civil"].values())):
    sys.exit(f"REFUSED: '{name}' is not a blank, unsaved DrawingN.dwg.")
if INFO.get("editingAllowed") is not True:
    sys.exit("REFUSED: the scratch drawing needs MCPALLOW before running this test.")
if INFO.get("civilDrawingUnits") != "Meters":
    sys.exit("REFUSED: the drawing is not metric. FILEDIA 0, NEW, Enter (metric template), FILEDIA 1, MCPALLOW.")
tag = uuid.uuid4().hex[:4]
ox, oy = 70000.0, 70000.0
OUT = Path(__file__).resolve().parent / "results"


def check(title, ok, detail=""):
    RESULTS[title] = "PASS" if ok else "FAIL"
    print(f"{RESULTS[title]:5} {title} {detail}", flush=True)


def note(title, detail=""):
    RESULTS[title] = "INFO"
    print(f"INFO  {title} {detail}", flush=True)


def show(title, out, cap=2500):
    text = json.dumps(out, indent=1, default=str)
    print(f"===== {title}\n{text if len(text) < cap else text[:cap] + chr(10) + '... (truncated)'}", flush=True)
    return out


def read(method, quiet=False, **params):
    try:
        out = call(method, {**params, "target": TARGET})
    except Exception as exc:     # noqa: BLE001
        out = {"_error": str(exc)}
    return out if quiet else show(method, out)


def edit(title, ops, must=True, cap=2500):
    global TARGET
    try:
        out = call("edit", {"operations": ops, "target": TARGET, "request_id": str(uuid.uuid4())}, timeout=EDIT_TIMEOUT)
    except Exception as exc:     # noqa: BLE001
        out = {"applied": False, "exception": str(exc)}
    show("edit: " + title, out, cap)
    if must:
        check(title, out.get("applied") is True and out.get("afterCommitSucceeded", True) is not False,
              str(out.get("error") or out.get("exception") or out.get("warnings") or "")[:400])
    return out


def result(out, i=0):
    try:
        return out["results"][i]["result"]
    except (KeyError, IndexError, TypeError):
        return {}


def run(fn):
    try:
        fn()
    except Exception as exc:     # noqa: BLE001
        check(f"{fn.__name__} ran without a test-script error", False, f"{type(exc).__name__}: {exc}")



# ---------------------------------------------------------------- fixture
EG, EG2, VOL = f"EG {tag}", f"EG2 {tag}", f"VOL {tag}"
grid = [[ox + i * 10, oy + j * 10, 20 + 0.02 * i * 10 + 0.01 * j * 10] for i in range(0, 21) for j in range(0, 21)]
grid2 = [[x, y, z + 1.5] for x, y, z in grid]
edit("fixture: two surfaces, a volume surface, a layer", [
    {"op": "surface_create", "name": EG, "points": grid},
    {"op": "surface_create", "name": EG2, "points": grid2},
    {"op": "surface_volume_create", "name": VOL, "base": EG, "comparison": EG2},
    {"op": "layer_create", "name": f"PTS {tag}"},
    {"op": "layer_create", "name": f"C-A {tag}"},
    {"op": "layer_create", "name": f"C-B {tag}"},
])
styles = read("list_styles", quiet=True, kind="point")
PSTYLE = ((styles.get("styles") or [{}])[0]).get("name")
lstyles = read("list_styles", quiet=True, kind="point_label")
LSTYLE = ((lstyles.get("styles") or [{}])[0]).get("name")


def points():
    G = f"G {tag}"
    pts = [{"x": ox + 5 + 10 * i, "y": oy + 5, "z": 0, "description": "MH" if i % 2 else "TREE"} for i in range(10)]
    pts[0]["number"] = 90001
    out = edit("cogo_points_add with number, style, layer, group", [
        {"op": "cogo_points_add", "points": pts, "style": PSTYLE, "label_style": LSTYLE, "layer": f"PTS {tag}", "point_group": G}])
    r = result(out)
    nums = r.get("numbers") or []
    check("cogo_points_add kept the given number", 90001 in nums, str(r)[:300])
    check("cogo_points_add put the points in the new group", "created" in str(r.get("pointGroup")), str(r)[:300])
    full = read("list_cogo_points", point_group=G, fields="full", limit=20)
    rows = full.get("points") or full.get("items") or []
    check("list_cogo_points point_group gives the 10 points", len(rows) == 10, str(len(rows)))
    check("full fields: layer and style", bool(rows) and rows[0].get("layer") == f"PTS {tag}" and rows[0].get("style") == PSTYLE, str(rows[:1])[:400])
    desc = read("list_cogo_points", quiet=True, description="MH", point_group=G)
    check("list_cogo_points description filter", len(desc.get("points") or []) == 5, str(len(desc.get("points") or [])))

    out = edit("cogo_points_edit elevation from surface", [{"op": "cogo_points_edit", "point_group": G, "elevation_from_surface": EG}])
    r = result(out)
    check("elevation_from_surface set all 10", (r.get("done") or {}).get("elevationFromSurface") == 10, str(r)[:400])
    z = read("list_cogo_points", quiet=True, numbers=[90001]).get("points") or [{}]
    check("point 90001 sits on the surface (about 20.15)", abs((z[0].get("elevation") or 0) - 20.15) < 0.05, str(z)[:200])
    out = edit("cogo_points_edit offset, rotation, lock", [{"op": "cogo_points_edit", "point_group": G, "elevation_offset": 1.0,
                                                               "marker_rotation_deg": 45, "label_rotation_deg": 10, "locked": True}])
    r = result(out)
    check("bulk offset / rotation / lock all 10", all(v == 10 for v in (r.get("done") or {}).values()) and len(r.get("done") or {}) == 4, str(r)[:400])
    out = edit("cogo_points_edit outside the surface reports notChanged", [
        {"op": "cogo_points_add", "points": [{"x": ox + 5000, "y": oy + 5000, "z": 3, "number": 90100}]},
        {"op": "cogo_points_edit", "numbers": [90100], "elevation_from_surface": EG}], must=False)
    r = result(out, 1)
    note("outside point", str(r)[:300])
    check("a point outside the surface is listed in notChanged", "90100" in str(r.get("notChanged")), str(r)[:300])
    edit("cogo_points_edit unlock, keys, reset labels", [{"op": "cogo_points_edit", "point_group": G, "locked": False,
                                                           "apply_description_keys": True, "reset_labels": "all"}])

    # renumber: shift inside the selection, then a conflict. The group lists point numbers, so after a renumber the
    # points are found by their window instead.
    WIN = [ox, oy, ox + 100, oy + 10]

    def current():
        return sorted(r["number"] for r in (read("list_cogo_points", quiet=True, window=WIN, limit=50).get("points") or []))
    before = current()
    out = edit("points_renumber offset +1 within the group", [{"op": "points_renumber", "point_group": G, "offset": 1}])
    r = result(out)
    check("renumber moved 10 points", r.get("renumbered") == 10, str(r)[:300])
    check("every number went up by one", current() == [n + 1 for n in before], str(current()))
    first = current()[0]
    out = edit("points_renumber map onto a taken number is refused", [{"op": "points_renumber", "map": {str(first): 90100}}], must=False)
    check("conflict refused", out.get("applied") is not True, str(out.get("error"))[:300])
    out = edit("points_renumber on_conflict next", [{"op": "points_renumber", "map": {str(first): 90100}, "on_conflict": "next"}])
    check("on_conflict next took a free number", result(out).get("tookNextFree") == 1, str(result(out))[:300])
    out = edit("points_renumber start / step", [{"op": "points_renumber", "numbers": current(), "start": 80000, "step": 10}])
    check("start/step renumbered", result(out).get("renumbered") == 10 and current() == list(range(80000, 80100, 10)), str(current()))

    # point group settings
    edit("udp classification for the group", [{"op": "udp_create", "classification": f"Survey {tag}",
                                               "properties": [{"name": "Depth", "type": "double"}]}])
    out = edit("point_group_set overrides and classification", [
        {"op": "point_group_set", "group": G, "description": "test", "udp_classification": f"Survey {tag}",
         "elevation_override": 50.0, "raw_description_override": "OVR"}], must=False)
    r = result(out)
    check("point_group_set applied", out.get("applied") is True, str(out.get("error") or r)[:400])
    check("elevation override reads back 50", r.get("elevationOverride") == 50.0, str(r)[:300])
    edit("point_group_set overrides off", [{"op": "point_group_set", "group": G, "elevation_override": False, "raw_description_override": False}])
    out = edit("udp_set on 10 points (lookup by number)", [{"op": "udp_set", "property": "Depth",
                                                            "points": list(range(80000, 80100, 10)), "value": 1.25}])
    vals = read("get_user_property_values", quiet=True, numbers=list(range(80000, 80100, 10)))
    note("udp values", str(vals)[:300])

    # description keys
    edit("description key with scale / rotation parameters", [
        {"op": "description_key_create", "code": f"K{tag}*", "key_set": f"KS {tag}", "point_style": PSTYLE,
         "scale_parameter": 1, "fixed_marker_rotation_deg": 30, "rotation_direction": "clockwise"},
        {"op": "description_key_create", "code": f"L{tag}*", "key_set": f"KS2 {tag}"}])
    out = edit("description_key_order", [{"op": "description_key_order", "order": [f"KS2 {tag}", f"KS {tag}"]}])
    order = result(out).get("searchOrder") or []
    check("KS2 searched first", order[:1] == [f"KS2 {tag}"], str(order))
    out = edit("description_key_delete", [{"op": "description_key_delete", "code": f"K{tag}*", "key_set": f"KS {tag}"}])
    check("key removed", result(out).get("remaining") == 0, str(result(out)))


def terrain():
    v = read("get_surface_volume", surface_name=VOL, polygon=[[ox, oy], [ox + 100, oy], [ox + 100, oy + 100], [ox, oy + 100]])
    check("bounded volume of the volume surface: fill about 1.5 x 10000", abs((v.get("fill") or 0) - 15000) < 1500, str(v))
    v2 = read("get_surface_volume", surface_name=EG2, polygon=[[ox, oy], [ox + 100, oy], [ox + 100, oy + 100], [ox, oy + 100]], datum=0)
    check("bounded volume against a datum is positive", (v2.get("fill") or 0) + (v2.get("cut") or 0) > 0, str(v2))
    s = read("sample_surface", surface=EG2, points=[[ox + 55, oy + 55]], slope=True)
    pt = (s.get("points") or [{}])[0]
    check("slope at a point is about 2.24 %", abs((pt.get("slopePercent") or 0) - 2.236) < 0.3, str(pt))
    note("direction at a point", str(pt.get("directionDeg")))
    out = edit("surface_tin_edit bulk add + set elevations", [{"op": "surface_tin_edit", "surface": EG,
        "add_vertices": [[ox + 15.5, oy + 15.5, 30], [ox + 25.5, oy + 25.5, 31], [ox + 35.5, oy + 35.5, 32]],
        "set_elevations": [[ox + 50, oy + 50, 25], [ox + 60, oy + 60, 25], [ox + 70, oy + 70, 26]]}])
    d = result(out).get("done") or {}
    check("3 vertices added, 3 elevations set", d.get("verticesAdded") == 3 and d.get("elevationsSet") == 3, str(d))
    ops = read("get_surface_operations", quiet=True, surface=EG)
    kinds = [o.get("kind") or o.get("type") for o in (ops.get("operations") or [])]
    note("surface operations after the bulk edit", str(kinds)[:400])
    out = edit("surface_tin_edit set_inside", [{"op": "surface_tin_edit", "surface": EG,
        "set_inside": [[ox + 100, oy + 100], [ox + 150, oy + 100], [ox + 150, oy + 150], [ox + 100, oy + 150]], "set_elevation": 18}])
    check("vertices inside set", (result(out).get("done") or {}).get("verticesSetInside", 0) > 0, str(result(out).get("done")))
    z = read("get_surface_elevation", quiet=True, surface_name=EG, x=ox + 125, y=oy + 125)
    check("pad is flat at 18", abs((z.get("elevation") or 0) - 18) < 0.01, str(z))

    out = edit("corridor_rebuild all", [{"op": "corridor_rebuild", "all": True}])
    check("corridor_rebuild all runs", out.get("applied") is True, str(result(out))[:200])


def network():
    lists = read("list_gravity_parts", quiet=True).get("partsLists", [])
    if not lists:
        note("network tests skipped", "no parts list in the template")
        return
    key = max(lists, key=lambda l: l.get("partFamilies") or 0)
    key = key.get("name") or key["handle"]
    parts = read("list_gravity_parts", quiet=True, parts_list=key)
    pf = [f for f in parts.get("pipeFamilies", []) if f.get("sizes")]
    sf = [f for f in parts.get("structureFamilies", []) if f.get("sizes") and f.get("partType") == "StructJunction"]
    round_pf = [f for f in pf if not any(w in f["family"].lower() for w in ("box", "rect", "ellip", "egg", "arch"))] or pf
    if not (round_pf and sf):
        note("network tests skipped", "no round pipe / junction family")
        return
    NET = f"San {tag}"
    edit("fixture: gravity network", [
        {"op": "pipe_network_create", "name": NET, "parts_list": key},
        {"op": "pipe_network_add", "network": NET,
         "structures": [{"id": "A1", "name": f"A1{tag}", "at": [ox + 20, oy + 20, 22.6], "sump": 19.0, "family": sf[0]["family"], "size_index": 0},
                        {"id": "A2", "name": f"A2{tag}", "at": [ox + 120, oy + 20, 24.6], "sump": 19.0, "family": sf[0]["family"], "size_index": 0}],
         "pipes": [{"name": f"PA{tag}", "start": [ox + 20, oy + 20, 20.3], "end": [ox + 120, oy + 20, 20.0],
                    "family": round_pf[0]["family"], "size_index": 0, "start_structure": f"A1{tag}", "end_structure": f"A2{tag}"}]}])
    out = edit("parts_set reference surface + description", [{"op": "parts_set", "network": NET, "reference_surface": EG2, "description": "bulk"}])
    d = result(out).get("done") or {}
    check("parts_set touched 3 parts", d.get("referenceSurface") == 3 and d.get("description") == 3, str(result(out))[:300])
    cov = read("network_cover_check", network=NET, min_cover=2.0, max_cover=10)
    check("cover check finds the shallow pipe", cov.get("violating") == 1, str(cov)[:400])
    out = edit("parts_set apply_rules on the pipe", [{"op": "parts_set", "network": NET, "pipes": "all", "apply_rules": True}], must=False)
    note("apply_rules", str(result(out) or out.get("error"))[:300])
    cov = read("network_cover_check", network=NET, min_cover=2.0, max_cover=10)
    check("after the design rules the pipe has its cover", cov.get("violating") == 0, str(cov)[:400])


def bulk_setters():
    bx, by = ox + 500, oy
    edit("block with an attribute, two references", [
        {"op": "draw_circle", "center": [bx, by], "radius": 2}])
    h = read("list_entities", quiet=True, type="CIRCLE", window=[bx - 3, by - 3, bx + 3, by + 3])
    c = [e["handle"] for e in (h.get("entities") or h.get("items") or [])]
    B = f"TB{tag}"
    edit("define block with TAG", [{"op": "block_define", "name": B, "handles": c[:1], "base": [bx, by]},
                                   {"op": "block_edit", "name": B, "add_attributes": [{"tag": "NO", "at": [0, 3]}]},
                                   {"op": "draw_block", "name": B, "at": [bx + 20, by]},
                                   {"op": "draw_block", "name": B, "at": [bx + 40, by]}])
    out = edit("attribute_set by block", [{"op": "attribute_set", "block": B, "attributes": {"NO": "X1"}}])
    check("attribute_set changed both references", result(out).get("references") == 2, str(result(out))[:300])
    out = edit("layer_set names with a wildcard", [{"op": "layer_set", "names": [f"C-* {tag}"], "color": 3}])
    check("two layers changed", result(out).get("layers") == 2, str(result(out))[:300])
    out = edit("object_set names", [{"op": "object_set", "kind": "surface", "names": [EG, EG2], "description": "bulk"}])
    check("two surfaces described", result(out).get("objects") == 2, str(result(out))[:300])


run(points)
run(terrain)
run(network)
run(bulk_setters)

print("\n===== summary")
fails = [k for k, v in RESULTS.items() if v == "FAIL"]
for k, v in RESULTS.items():
    print(f"{v:5} {k}")
print("\nALL PASS" if not fails else f"\n{len(fails)} FAILED")
