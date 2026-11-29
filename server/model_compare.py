"""Model vs drawing (roadmap #8): compare a SewerGEMS or WaterGEMS export with the network in the open drawing.

Facts only: what differs between the model and the drawing, beyond the given tolerances. No pass / fail and no design
judgement - the client decides what the differences mean.

Matching: by the import tag every imported part carries since 0.24 (XData C3DMCP: source model, element ID, run,
read with get_source_tags). Parts without a tag (drawn before 0.24 or by hand) are matched by the name the import
gives them, and marked matchedBy: "name".

    SewerGEMS: manholes / outfalls -> structures (rim, sump, position), conduits -> pipes (inverts at both ends,
               inner diameter, plan length, the structures at each end = connectivity and flow direction).
    WaterGEMS: pipes -> pressure pipes (the import may cut one model pipe into pieces 'P-1.1', 'P-1.2' at valves /
               taps: their lengths are summed), size and material as written in the part description by the import,
               end positions against the model nodes; PRVs -> appurtenances. Pieces the import adds from CAD layers
               (service taps, gate valves) are not model elements and are not compared.
"""
from __future__ import annotations

import math
import re
from collections import defaultdict
from typing import Any

import sewergems
import watergems
from bridge_client import _check_cancelled, call, drawing_target

LIST_LIMIT = 1000          # entries per list in the reply
DEFAULT_TOLERANCES = {"level": 0.005, "length": 0.05, "position": 0.05, "diameter_pct": 5.0, "fitting": 0.3}
# fitting (WaterGEMS): how far a pressure pipe end may stop short of its node because a fitting or valve sits there
# (measured live on the sample: 0.055 - 0.27 m, tees to reducers and crosses); per pipe end


# --------------------------------------------------------------------------- helpers


def _tolerances(params: dict[str, Any]) -> dict[str, float]:
    tol = dict(DEFAULT_TOLERANCES)
    given = params.get("tolerances")
    if given is None:
        given = {}
    if not isinstance(given, dict):
        raise ValueError("'tolerances' must be an object, e.g. {\"level\": 0.01, \"length\": 0.1}.")
    for key, value in given.items():
        if key not in tol:
            raise ValueError(f"Unknown tolerance '{key}'. Known: {', '.join(tol)}.")
        if not _finite(value) or value < 0:
            raise ValueError(f"Tolerance '{key}' must be a non-negative number.")
        tol[key] = float(value)
    return tol


def _file_name(path: str) -> str:
    """The file name the import writes in its tag (Path(...).name on Windows; either separator here)."""
    return re.split(r"[\\/]", path)[-1]


def _finite(value: Any) -> bool:
    if type(value) not in (int, float):
        return False
    try:
        return math.isfinite(value)
    except OverflowError:
        return False


def _point(value: Any, dimensions: int) -> bool:
    return isinstance(value, list) and len(value) >= dimensions and all(_finite(v) for v in value[:dimensions])


def _r(value: float | None, digits: int = 3) -> float | None:
    return None if value is None else round(value, digits)


class _Report:
    def __init__(self) -> None:
        self.differences: list[dict[str, Any]] = []
        self.only_model: list[dict[str, Any]] = []
        self.only_drawing: list[dict[str, Any]] = []
        self.duplicates: list[dict[str, Any]] = []
        self.matched = {"byTag": 0, "byName": 0}

    def diff(self, kind: str, model_id: str, part: dict[str, Any], field: str, model: Any, drawing: Any,
             delta: float | None = None, note: str | None = None) -> None:
        row = {"kind": kind, "id": model_id, "name": part.get("name"), "handle": part.get("handle"),
               "field": field, "model": model, "drawing": drawing}
        if delta is not None:
            row["delta"] = round(delta, 4)
        if note:
            row["note"] = note
        self.differences.append(row)

    def number(self, kind: str, model_id: str, part: dict[str, Any], field: str, model: float | None,
               drawing: float | None, tolerance: float) -> None:
        if drawing is not None and not _finite(drawing):
            self.diff(kind, model_id, part, field, _r(model), drawing, note="drawing measurement unavailable")
            return
        if model is None and drawing is None:
            return
        if model is None or drawing is None:
            self.diff(kind, model_id, part, field, _r(model), _r(drawing), note="missing on one side")
        elif abs(drawing - model) > tolerance:
            self.diff(kind, model_id, part, field, _r(model), _r(drawing), drawing - model)

    def result(self, head: dict[str, Any]) -> dict[str, Any]:
        def cut(rows: list[dict[str, Any]]) -> list[dict[str, Any]]:
            return rows[:LIST_LIMIT]
        fields: dict[str, int] = defaultdict(int)
        for d in self.differences:
            fields[f"{d['kind']}.{d['field']}"] += 1
        out = {
            **head,
            "matched": self.matched,
            "differenceCount": len(self.differences),
            "differencesByField": dict(sorted(fields.items())),
            "onlyInModelCount": len(self.only_model),
            "onlyInDrawingCount": len(self.only_drawing),
            "identical": not (self.differences or self.only_model or self.only_drawing or self.duplicates),
            "differences": cut(self.differences),
            "onlyInModel": cut(self.only_model),
            "onlyInDrawing": cut(self.only_drawing),
        }
        if self.duplicates:
            out["duplicateTagCount"] = len(self.duplicates)
            out["duplicateTags"] = cut(self.duplicates)
        if max(len(self.differences), len(self.only_model), len(self.only_drawing), len(self.duplicates)) > LIST_LIMIT:
            out["listsTruncatedAt"] = LIST_LIMIT
        return out


def _tags(handles: list[str], target: Any) -> dict[str, dict[str, Any]]:
    """Read every tag so a different import is distinguishable from an untagged part."""
    out: dict[str, dict[str, Any]] = {}
    for i in range(0, len(handles), 20000):
        _check_cancelled()
        data = call("get_source_tags", {"handles": handles[i:i + 20000], "limit": 20000, "target": target})
        if data.get("truncated"):
            raise ValueError("Incomplete source tag lookup. The drawing cannot be compared reliably.")
        for row in data["objects"]:
            out[row["handle"]] = row
    return out


def _source_parts(parts: list[dict[str, Any]], tags: dict[str, dict[str, Any]], source: str,
                  report: _Report, kind: str) -> list[dict[str, Any]]:
    selected = []
    for part in parts:
        tag = tags.get(part["handle"])
        if tag is None or tag["source"].casefold() == source.casefold():
            selected.append(part)
        else:
            report.only_drawing.append({"kind": kind, "handle": part["handle"], "name": part.get("name"),
                                        "source": tag["source"], "id": tag["sourceId"],
                                        "note": "tag belongs to another source"})
    return selected


def _match(parts: list[dict[str, Any]], tags: dict[str, dict[str, Any]], model_ids: set[str],
           name_of: dict[str, str], report: _Report, kind: str) -> dict[str, dict[str, Any]]:
    """model id -> drawing part. Tag first; untagged parts by the name the import would give them."""
    by_id: dict[str, dict[str, Any]] = {}
    untagged: list[dict[str, Any]] = []
    for part in parts:
        tag = tags.get(part["handle"])
        if tag is None:
            untagged.append(part)
            continue
        sid = tag["sourceId"]
        if sid in by_id:
            report.duplicates.append({"kind": kind, "id": sid, "handles": [by_id[sid]["handle"], part["handle"]]})
            continue
        by_id[sid] = {**part, "_by": "tag"}
    names = {v.casefold(): k for k, v in name_of.items()}
    for part in untagged:
        sid = names.get((part.get("name") or "").casefold())
        if sid is not None and sid not in by_id:
            by_id[sid] = {**part, "_by": "name"}
        else:
            report.only_drawing.append({"kind": kind, "name": part.get("name"), "handle": part["handle"],
                                        "note": "no import tag and no model element of this name"})
    for sid, part in list(by_id.items()):
        if sid not in model_ids:
            report.only_drawing.append({"kind": kind, "id": sid, "name": part.get("name"), "handle": part["handle"],
                                        "note": "tagged with an element ID the export does not have"})
            del by_id[sid]
        else:
            report.matched["byTag" if part["_by"] == "tag" else "byName"] += 1
    return by_id


def _all(action: str, key: str, network: str, target: Any) -> list[dict[str, Any]]:
    data = call(action, {"network_name": network, "limit": 5000, "target": target})
    if data.get("truncated"):
        raise ValueError(f"{action}: network '{network}' has more than 5,000 parts; compare is limited to 5,000.")
    return data[key]


# --------------------------------------------------------------------------- SewerGEMS


def _sewergems(params: dict[str, Any], target: Any, tol: dict[str, float]) -> dict[str, Any]:
    data = sewergems.read(params)
    rename = sewergems.read_rename(params.get("rename_csv"))
    nodes, pipes = data["nodes"], data["pipes"]
    network = params.get("network") or sewergems.DEFAULTS["network"]
    source_text = params.get("source") or f"SewerGEMS: {_file_name(data['source'])}"

    structures = _all("list_structures", "structures", network, target)
    dpipes = _all("list_pipes", "pipes", network, target)
    tags = _tags([s["handle"] for s in structures] + [p["handle"] for p in dpipes], target)
    report = _Report()

    st_names = {label: sewergems._name(rename, label) for label in nodes}
    selected = _source_parts(structures, tags, source_text, report, "structure")
    st_by_id = _match(selected, tags, set(nodes), st_names, report, "structure")
    pipe_names = {p["label"]: f"P {sewergems._name(rename, p['start'])}" for p in pipes}
    selected = _source_parts(dpipes, tags, source_text, report, "pipe")
    pipe_by_id = _match(selected, tags, {p["label"] for p in pipes}, pipe_names, report, "pipe")
    id_of_handle = {s["handle"]: sid for sid, s in st_by_id.items()}

    for label, n in nodes.items():
        _check_cancelled()
        s = st_by_id.get(label)
        if s is None:
            report.only_model.append({"kind": "structure", "id": label, "expectedName": st_names[label]})
            continue
        loc = s.get("location")
        if not _point(loc, 2):
            report.diff("structure", label, s, "position", [n["x"], n["y"]], None, note="drawing position unavailable")
        else:
            off = math.hypot(loc[0] - n["x"], loc[1] - n["y"])
            if off > tol["position"]:
                report.diff("structure", label, s, "position", [n["x"], n["y"]], [_r(loc[0]), _r(loc[1])], off)
        report.number("structure", label, s, "rim", n["ground"], s.get("rimElevation"), tol["level"])
        report.number("structure", label, s, "sump", n["invert"], s.get("sumpElevation"), tol["level"])
        if s.get("name") != st_names[label]:
            report.diff("structure", label, s, "name", st_names[label], s.get("name"), note="renamed in the drawing")

    for p in pipes:
        _check_cancelled()
        d = pipe_by_id.get(p["label"])
        if d is None:
            report.only_model.append({"kind": "pipe", "id": p["label"], "expectedName": pipe_names[p["label"]],
                                      "from": p["start"], "to": p["stop"]})
            continue
        # connectivity and direction: the structures at the drawing pipe's start and end, as model labels
        up, down = id_of_handle.get(d.get("startStructure")), id_of_handle.get(d.get("endStructure"))
        start, end = d.get("start"), d.get("end")
        reversed_ = up == p["stop"] and down == p["start"]
        if reversed_ or (up == p["start"] and down == p["stop"]):
            flow = d.get("flowDirection")
            expected = "EndToStart" if reversed_ else "StartToEnd"
            if flow != expected:
                report.diff("pipe", p["label"], d, "flowDirection", expected, flow,
                            note="Civil 3D flow direction relative to the pipe's geometric ends")
        if reversed_:
            report.diff("pipe", p["label"], d, "direction", f"{p['start']} -> {p['stop']}", f"{up} -> {down}",
                        note="the geometric start and end are reversed")
            up, down, start, end = down, up, end, start
        if up != p["start"]:
            report.diff("pipe", p["label"], d, "upstreamStructure", p["start"], up or d.get("startStructure"),
                        note=None if up else "not connected, or connected to an unmatched structure")
        if down != p["stop"]:
            report.diff("pipe", p["label"], d, "downstreamStructure", p["stop"], down or d.get("endStructure"),
                        note=None if down else "not connected, or connected to an unmatched structure")
        bore = sewergems.inner_diameter_m(d.get("innerDiameterOrWidth"))
        if bore is None:
            report.diff("pipe", p["label"], d, "diameterMm", p["diameter_mm"], None,
                        note="drawing bore unavailable; invert elevations cannot be compared")
        elif p["diameter_mm"]:
            # the import picks the nearest catalogue bore within +5 % (e.g. 191 -> 200 mm)
            if abs(bore * 1000 - p["diameter_mm"]) > max(0.5, p["diameter_mm"] * tol["diameter_pct"] / 100):
                report.diff("pipe", p["label"], d, "diameterMm", p["diameter_mm"], round(bore * 1000, 1),
                            bore * 1000 - p["diameter_mm"])
        if bore is not None:
            report.number("pipe", p["label"], d, "invertUp", p["inv_start"],
                          start[2] - bore / 2 if _point(start, 3) else None, tol["level"])
            report.number("pipe", p["label"], d, "invertDown", p["inv_stop"],
                          end[2] - bore / 2 if _point(end, 3) else None, tol["level"])
        plan = math.hypot(end[0] - start[0], end[1] - start[1]) if _point(start, 2) and _point(end, 2) else None
        a, b = nodes.get(p["start"]), nodes.get(p["stop"])
        model_len = p["length"] if p["length"] is not None else (math.hypot(a["x"] - b["x"], a["y"] - b["y"]) if a and b else None)
        report.number("pipe", p["label"], d, "length2d", model_len, plan, tol["length"])
        if d.get("name") != pipe_names[p["label"]]:
            report.diff("pipe", p["label"], d, "name", pipe_names[p["label"]], d.get("name"), note="renamed in the drawing")

    head = {"model": "sewergems", "source": data["source"], "tagSource": source_text, "network": network, "target": target,
            "tolerances": tol,
            "counts": {"model": {"nodes": len(nodes), "conduits": len(pipes)},
                       "drawing": {"structures": len(structures), "pipes": len(dpipes)}},
            "notes": ["Pipe inverts are the drawing pipe's centreline level minus half its inner diameter, as the import "
                      "places them.", "Facts only: judge the differences against the project's criteria."]}
    return report.result(head)


# --------------------------------------------------------------------------- WaterGEMS

_PIECE = re.compile(r"^(?P<base>.+)\.(?P<n>\d+)$")
_DESCRIPTION = re.compile(r"^\s*(?P<material>\S+)\s+Ø\s*(?P<size>\d+(?:\.\d+)?)", re.IGNORECASE)


def _watergems(params: dict[str, Any], target: Any, tol: dict[str, float]) -> dict[str, Any]:
    o = watergems._options(params)
    data = watergems.read(params)
    if data.get("duplicates"):
        raise ValueError("Conflicting WaterGEMS export rows: " + "; ".join(data["duplicates"]))
    nodes, pipes = data["nodes"], data["pipes"]
    network = params.get("network") or watergems.DEFAULTS["network"]
    source_text = params.get("source") or f"WaterGEMS: {_file_name(data['source'])}"
    labels = {p["label"] for p in pipes}

    dpipes = _all("list_pressure_pipes", "pipes", network, target)
    net_row = next((n for n in call("list_pressure_networks", {"target": target}).get("pressureNetworks", [])
                    if (n.get("name") or "").casefold() == network.casefold()), {})
    surface = net_row.get("referenceSurface")
    appurtenances = _all("list_pressure_appurtenances", "appurtenances", network, target)
    tags = _tags([p["handle"] for p in dpipes] + [a["handle"] for a in appurtenances], target)
    report = _Report()

    # pipes: tagged pieces grouped by their model pipe; untagged ones by name (same ids as names in the import)
    pieces: dict[str, list[dict[str, Any]]] = defaultdict(list)
    tagged_pipes: dict[str, str] = {}
    for d in _source_parts(dpipes, tags, source_text, report, "pipe"):
        tag = tags.get(d["handle"])
        key, by = (tag["sourceId"], "tag") if tag else (d.get("name") or "", "name")
        base = key if key in labels else (m["base"] if (m := _PIECE.match(key)) and m["base"] in labels else None)
        if base is not None:
            if tag:
                first_handle = tagged_pipes.setdefault(key, d["handle"])
                if first_handle != d["handle"]:
                    report.duplicates.append({"kind": "pipe", "id": key, "handles": [first_handle, d["handle"]]})
            pieces[base].append({**d, "_by": by})
        elif tag is None:
            report.only_drawing.append({"kind": "pipe", "name": d.get("name"), "handle": d["handle"],
                                        "note": "no import tag and no model pipe of this name"})
        elif not (re.fullmatch(r"S-\d+(?:\.\d+)?", key) and
                  str(d.get("objectDescription") or "").endswith(" SERVICE")):
            report.only_drawing.append({"kind": "pipe", "id": key, "handle": d["handle"], "name": d.get("name"),
                                        "note": "tagged pipe is absent from the export"})
    for p in pipes:
        _check_cancelled()
        group = pieces.get(p["label"])
        if not group:
            report.only_model.append({"kind": "pipe", "id": p["label"], "from": p["start"], "to": p["stop"]})
            continue
        report.matched["byTag" if all(g["_by"] == "tag" for g in group) else "byName"] += 1
        first = group[0]
        part = {"name": ", ".join(sorted(g.get("name") or "" for g in group)), "handle": first["handle"]}
        # length: the import draws node to node; the pieces stop short at every fitting and valve, so their plan
        # lengths may fall short of the node-to-node distance by up to 'fitting' per piece end. WaterGEMS's own (user)
        # length is reported beside it, not compared (it is not what the import draws).
        a, b = nodes.get(p["start"]), nodes.get(p["stop"])
        lengths = [g.get("length2d") for g in group]
        if a and b and all(_finite(v) for v in lengths):
            node_dist = math.hypot(a["x"] - b["x"], a["y"] - b["y"])
            delta = sum(lengths) - node_dist
            if delta > tol["length"] or delta < -(tol["length"] + tol["fitting"] * 2 * len(group)):
                report.diff("pipe", p["label"], part, "length2d", round(node_dist, 3), round(sum(lengths), 3), delta,
                            note=f"node to node, {len(group)} piece(s); WaterGEMS length {p['length']}")
        elif a and b:
            report.diff("pipe", p["label"], part, "length2d", _r(math.hypot(a["x"] - b["x"], a["y"] - b["y"])),
                        None, note="one or more drawing piece lengths unavailable")
        # end positions: the outer piece end nearest each node, allowing one fitting
        ends = [tuple(e[:2]) for g in group for e in (g.get("start"), g.get("end")) if _point(e, 2)]
        if len(ends) != 2 * len(group):
            report.diff("pipe", p["label"], part, "pieceEnds", 2 * len(group), len(ends),
                        note="one or more drawing endpoints unavailable")
        for end_name, label in (("startPosition", p["start"]), ("endPosition", p["stop"])):
            n = nodes.get(label)
            if n is None or not ends:
                continue
            off = min(math.hypot(x - n["x"], y - n["y"]) for x, y in ends)
            if off > tol["position"] + tol["fitting"]:
                report.diff("pipe", p["label"], part, end_name, [n["x"], n["y"]], None, off,
                            note=f"no piece end within {round(tol['position'] + tol['fitting'], 3)} m of node {label}")
        # size and material: what the import wrote in the description ("PVC Ø110 L=..")
        nominal = watergems.nominal_mm(p["material"], p["diameter_mm"], o.get("sizes")) if p["diameter_mm"] else None
        for g in group:
            m = _DESCRIPTION.match(str(g.get("objectDescription") or ""))
            if not m:
                report.diff("pipe", p["label"], {"name": g.get("name"), "handle": g["handle"]}, "description",
                            f"{p['material'].upper()} Ø{nominal}", g.get("objectDescription"),
                            note="the description no longer states material and size")
                continue
            if m["material"].casefold() != p["material"].casefold():
                report.diff("pipe", p["label"], {"name": g.get("name"), "handle": g["handle"]}, "material",
                            p["material"], m["material"])
            if nominal is not None and abs(float(m["size"]) - nominal) > 0.5:
                report.diff("pipe", p["label"], {"name": g.get("name"), "handle": g["handle"]}, "nominalMm",
                            nominal, float(m["size"]))
        # cover: the import lays every pipe 'cover' below ground; report Civil 3D's minimum cover when it has one
        covers = [g.get("minCover") for g in group if _finite(g.get("minCover"))]
        if surface and len(covers) != len(group):
            report.diff("pipe", p["label"], part, "minCover", o["cover"], None,
                        note="one or more drawing piece covers unavailable")
        if surface and covers and min(covers) < o["cover"] - tol["level"]:
            report.diff("pipe", p["label"], part, "minCover", o["cover"], min(covers), min(covers) - o["cover"],
                        note="against the import's cover parameter, measured to the network's reference surface")

    # PRVs: appurtenances tagged (or named) with the node label
    prvs = {k for k, n in nodes.items() if n["kind"] == "prv"}
    used = {p["start"] for p in pipes} | {p["stop"] for p in pipes}
    found: dict[str, tuple[str, bool]] = {}
    candidates = _source_parts(appurtenances, tags, source_text, report, "appurtenance")
    for a in sorted(candidates, key=lambda part: part["handle"] not in tags):
        tag = tags.get(a["handle"])
        key = tag["sourceId"] if tag else (a.get("name") or "")
        if key in prvs:
            if key in found:
                previous, tagged = found[key]
                if tagged and tag:
                    report.duplicates.append({"kind": "prv", "id": key, "handles": [previous, a["handle"]]})
                else:
                    report.only_drawing.append({"kind": "prv", "id": key, "handle": a["handle"],
                                                "note": "another appurtenance matched this PRV"})
                continue
            found[key] = a["handle"], bool(tag)
            report.matched["byTag" if tag else "byName"] += 1
            n = nodes[key]
            loc = a.get("location")
            if not _point(loc, 2):
                report.diff("prv", key, a, "position", [n["x"], n["y"]], None, note="drawing position unavailable")
            elif math.hypot(loc[0] - n["x"], loc[1] - n["y"]) > tol["position"]:
                report.diff("prv", key, a, "position", [n["x"], n["y"]], [_r(loc[0]), _r(loc[1])],
                            math.hypot(loc[0] - n["x"], loc[1] - n["y"]))
        elif tag and not (re.fullmatch(r"GV:.+:\d+", key) and
                          str(a.get("objectDescription") or "").startswith("GATE VALVE ")):
            report.only_drawing.append({"kind": "appurtenance", "id": key, "handle": a["handle"], "name": a.get("name"),
                                        "note": "tagged appurtenance does not match a model PRV"})
    for k in sorted((prvs & used) - found.keys()):
        report.only_model.append({"kind": "prv", "id": k, "note": "no appurtenance tagged or named with this PRV "
                                  "(the import uses a gate valve when the parts list has no PRV of that size)"})

    head = {"model": "watergems", "source": data["source"], "tagSource": source_text, "network": network, "target": target,
            "tolerances": tol, "cover": o["cover"], "referenceSurface": surface,
            "counts": {"model": {"pipes": len(pipes), "nodes": len(nodes), "prvs": len(prvs)},
                       "drawing": {"pipes": len(dpipes), "appurtenances": len(appurtenances)}},
            "notes": ["A model pipe cut into pieces by the import (valves, taps) is compared as one: plan lengths "
                      "summed against the node-to-node distance (short by up to 'fitting' per piece end), end positions from "
                      "the outer piece ends (within position + fitting).",
                      *([] if surface else ["The network has no reference surface: cover is not compared."]), "Service taps and gate valves from CAD layers are not model "
                      "elements and are not compared.", "Facts only: judge the differences against the project's criteria."]}
    return report.result(head)


# --------------------------------------------------------------------------- entry


def compare(params: dict[str, Any]) -> dict[str, Any]:
    model = params.get("model")
    if not isinstance(model, str) or model.lower() not in ("sewergems", "watergems"):
        raise ValueError("model_compare needs model: 'sewergems' or 'watergems', plus the export as for sewergems_check / watergems_check.")
    for name in ("network", "source"):
        value = params.get(name)
        if value is not None and (not isinstance(value, str) or not value.strip()):
            raise ValueError(f"'{name}' must be nonempty text.")
    tol = _tolerances(params)
    target_params = {"target": drawing_target(params)} if params.get("target") is not None else {}
    info = call("get_drawing_info", target_params)
    if info.get("civilDrawingUnits") != "Meters":
        raise ValueError("model_compare requires a Civil 3D drawing set to metres.")
    return _sewergems(params, info["target"], tol) if model.lower() == "sewergems" else _watergems(params, info["target"], tol)
