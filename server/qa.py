"""QA checks computed here from read actions (no extra plugin code needed)."""
from __future__ import annotations

import re
from typing import Any

from bridge_client import _check_cancelled, call, drawing_target

# Names Civil 3D generates itself, e.g. "Surface1", "Alignment - (3)", "Pipe Network - (2)".
DEFAULT_NAME_RX = re.compile(
    r"^(Surface|Alignment|Pipe Network|Network|Pressure Network|Pipe Run)[\s\-]*\(?\d+\)?$", re.IGNORECASE)


MAX_PATTERN_CHARS = 300
MAX_LAYER_NAME_CHARS = 255   # AutoCAD's own limit for a symbol name


def check_layer_names(pattern: str, skip_xref_layers: bool = True, target: Any = None) -> dict[str, Any]:
    # These limits bound input size. The standard regex engine has no per-match execution deadline.
    if len(pattern) > MAX_PATTERN_CHARS:
        raise ValueError(f"The pattern is {len(pattern)} characters; the limit is {MAX_PATTERN_CHARS}.")
    try:
        rx = re.compile(pattern)
    except re.error as exc:
        raise ValueError(f"Invalid regular expression: {exc}") from None

    params: dict[str, Any] = {"limit": 20000}
    if target is not None:
        params["target"] = target
    data = call("list_layers", params)
    checked, bad = 0, []
    for layer in data["layers"]:
        name = layer["name"]
        if name in ("0", "Defpoints"):
            continue
        if skip_xref_layers and (layer.get("xref") or "|" in name):
            continue
        checked += 1
        _check_cancelled()
        if len(name) > MAX_LAYER_NAME_CHARS or not rx.fullmatch(name):
            bad.append(name)
    return {
        "target": drawing_target(data),
        "pattern": pattern,
        "checked": checked,
        "nonConformingCount": len(bad),
        "nonConforming": sorted(bad)[:200],
        "listTruncated": len(bad) > 200,
        "layersTruncatedAtSource": data.get("truncated", False),
    }


def check_default_names(target: Any = None) -> dict[str, Any]:
    flagged: dict[str, list[str]] = {}
    totals: dict[str, int] = {}
    truncated: list[str] = []
    for label, method, key in (
        ("surfaces", "list_surfaces", "surfaces"),
        ("alignments", "list_alignments", "alignments"),
        ("pipeNetworks", "list_pipe_networks", "pipeNetworks"),
        ("pressureNetworks", "list_pressure_networks", "pressureNetworks"),
    ):
        params: dict[str, Any] = {"limit": 5000}
        if target is not None:
            params["target"] = target
        data = call(method, params)
        if target is None:
            target = drawing_target(data)
        items = data[key]
        # 'total' counts every object even when the list was cut at 'limit'; fall back for actions without paging.
        totals[label] = data.get("total", len(items))
        if data.get("truncated"):
            truncated.append(label)
        flagged[label] = [i["name"] for i in items if DEFAULT_NAME_RX.match(i.get("name") or "")]
    return {"target": target, "totals": totals, "defaultNamed": flagged, "totalFlagged": sum(len(v) for v in flagged.values()),
            **({"truncated": truncated} if truncated else {})}


# --------------------------------------------------------------------------- drawing health checks (roadmap #19)

QA_CHECKS = ("layer_0", "unused", "lonely_structures", "open_pipe_ends", "out_of_date")
SAMPLE = 50   # handles listed per finding


def _layer_0(target: Any) -> dict[str, Any]:
    data = call("count_entities", {"layer": "0", "group_by": "type", "target": target})
    sample = call("list_entities", {"layer": "0", "limit": SAMPLE, "target": target}) if data["total"] else {"entities": []}
    return {"count": data["total"], "byType": {g["key"]: g["count"] for g in data["groups"]},
            "sample": [{"handle": e["handle"], "type": e["type"]} for e in sample.get("entities", [])],
            "scope": "model space"}


def _unused(target: Any) -> dict[str, Any]:
    data = call("list_unused", {"target": target})
    return {"count": data["total"], "byKind": data["unused"], "note": data.get("note")}


def _networks(target: Any) -> list[str]:
    return [n["name"] for n in call("list_pipe_networks", {"target": target})["pipeNetworks"]]


def _lonely_structures(target: Any, networks: list[str]) -> dict[str, Any]:
    rows, incomplete = [], []
    for net in networks:
        _check_cancelled()
        data = call("list_structures", {"network_name": net, "limit": 5000, "target": target})
        if data.get("truncated"):
            incomplete.append(net)
        rows += [{"network": net, "name": s["name"], "handle": s["handle"]}
                 for s in data["structures"] if s.get("connectedPipes") == 0]
    return {"count": len(rows), "structures": rows[:500], **({"truncated": True} if len(rows) > 500 or incomplete else {}),
            **({"incompleteNetworks": incomplete, "countIsLowerBound": True} if incomplete else {})}


def _open_pipe_ends(target: Any, networks: list[str]) -> dict[str, Any]:
    rows, incomplete = [], []
    for net in networks:
        _check_cancelled()
        data = call("list_pipes", {"network_name": net, "limit": 5000, "target": target})
        if data.get("truncated"):
            incomplete.append(net)
        for p in data["pipes"]:
            free = [end for end, key in (("start", "startStructure"), ("end", "endStructure")) if not p.get(key)]
            if free:
                rows.append({"network": net, "name": p["name"], "handle": p["handle"], "freeEnds": free})
    return {"count": len(rows), "pipes": rows[:500], **({"truncated": True} if len(rows) > 500 or incomplete else {}),
            **({"incompleteNetworks": incomplete, "countIsLowerBound": True} if incomplete else {}),
            "note": "Gravity pipes only. A free end can be intended (e.g. a stub for a future connection)."}


def _out_of_date(target: Any) -> dict[str, Any]:
    surfaces = [{"name": s["name"], "handle": s["handle"]}
                for s in call("list_surfaces", {"target": target})["surfaces"] if s.get("outOfDate") is True]
    corridors = [{"name": c["name"], "handle": c["handle"]}
                 for c in call("list_corridors", {"target": target})["corridors"] if c.get("outOfDate") is True]
    return {"count": len(surfaces) + len(corridors), "surfaces": surfaces, "corridors": corridors,
            "note": "Rebuild with surface_rebuild / corridor_rebuild."}


def qa_checks(params: dict[str, Any]) -> dict[str, Any]:
    """Drawing health facts: objects on layer 0, purgeable AutoCAD records, structures without pipes, gravity pipes with
    a free end, out-of-date surfaces and corridors. Counts and handles only - what to fix is the client's call."""
    wanted = params.get("checks")
    if wanted is None:
        wanted = list(QA_CHECKS)
    if not isinstance(wanted, list) or not all(isinstance(c, str) for c in wanted):
        raise ValueError(f"'checks' must be a list of: {', '.join(QA_CHECKS)}.")
    unknown = sorted(set(wanted) - set(QA_CHECKS))
    if unknown:
        raise ValueError(f"Unknown check(s) {', '.join(unknown)}. Available: {', '.join(QA_CHECKS)}.")
    target = params.get("target")
    if target is None:
        target = call("get_drawing_info")["target"]
    networks = _networks(target) if {"lonely_structures", "open_pipe_ends"} & set(wanted) else []
    results: dict[str, Any] = {}
    for check in QA_CHECKS:
        if check not in wanted:
            continue
        _check_cancelled()
        if check == "layer_0":
            results[check] = _layer_0(target)
        elif check == "unused":
            results[check] = _unused(target)
        elif check == "lonely_structures":
            results[check] = _lonely_structures(target, networks)
        elif check == "open_pipe_ends":
            results[check] = _open_pipe_ends(target, networks)
        else:
            results[check] = _out_of_date(target)
    return {"target": target, "checks": results, "findings": {k: v["count"] for k, v in results.items()}}
