"""Live test of 0.28 (run_v028.bat): corridor and quantity pack (A) and network and sheet items (B).

A corridor_transitions_set (sets, export / import CSV), corridor_baseline_set, corridor_region_edit match / clear /
  remove_overridden, pay_items_set, quantity_report, section_view_group_set, profile_views_stacked_create,
  superelevation_view_create; reads get_corridor_transitions / regions / codes, get_pay_items.
B profile_view_overrides_set, profile_hatch_set, label_group_member_set, surface_operations_set, point_group_create
  custom_query / point_groups, surface_definition_add point_file; reads get_profile_view_overrides, get_label_group,
  get_surface_operations.

Run it in a NEW unsaved METRIC drawing (DrawingN from the metric template, after MCPALLOW). It builds its own fixture
(surface, alignment, profiles, assembly, corridor, sample lines, material list, gravity network, points) and does not
save the drawing; quit Civil 3D with "No" afterwards. Output: tests\\results\\v028.txt; CSV / report files go to
tests\\results\\.
"""
import glob
import json
import os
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
ACADVER = str(INFO.get("acadVersion") or INFO.get("version") or "")
tag = uuid.uuid4().hex[:4]
ox, oy = 30000.0, 30000.0
OUT = Path(__file__).resolve().parent / "results"
OUT.mkdir(exist_ok=True)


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
    try:
        out = call("edit", {"operations": ops, "target": TARGET, "request_id": str(uuid.uuid4())}, timeout=EDIT_TIMEOUT)
    except Exception as exc:     # noqa: BLE001
        out = {"applied": False, "exception": str(exc)}
    show("edit: " + title, out, cap)
    if must:
        check(title, out.get("applied") is True, str(out.get("error") or out.get("exception") or "")[:300])
    return out


def refused(title, ops, needle=""):
    out = edit(title, ops, must=False, cap=800)
    err = str(out.get("error") or out.get("exception") or "")
    check(title + " (refused)", out.get("applied") is False and needle.lower() in err.lower(), err[:200])
    return out


def result(out, i=0):
    try:
        return out["results"][i]["result"]
    except (KeyError, IndexError, TypeError):
        return {}


# ---------------------------------------------------------------- fixture
eg, al, cor = f"EG {tag}", f"AL {tag}", f"COR {tag}"
fg, egp, asm = f"{al} FG", f"{al} EG", f"ASM {tag}"
grp, pv = f"SLG {tag}", f"PV {tag}"
grid = [[ox + i * 20, oy + j * 20, 10 + 0.02 * i * 20 + 0.01 * j * 20] for i in range(-1, 13) for j in range(-5, 6)]
edit("fixture: terrain, road, corridor, sample lines, profile view", [
    {"op": "surface_create", "name": eg, "points": grid},
    {"op": "alignment_create", "name": al, "points": [[ox, oy], [ox + 200, oy]]},
    {"op": "profile_from_surface", "alignment": al, "surface": eg, "name": egp},
    {"op": "profile_create", "alignment": al, "name": fg, "pvis": [[0, 9.0], [200, 13.0]]},
    {"op": "assembly_create", "name": asm, "at": [ox, oy - 400], "subassemblies": [
        {"class": "LaneSuperelevationAOR", "side": "Right"}, {"class": "LaneSuperelevationAOR", "side": "Left"}]},
    {"op": "corridor_create", "name": cor, "alignment": al, "profile": fg, "assembly": asm},
    {"op": "corridor_region_edit", "corridor": cor, "region": "RG-1", "frequency": {"tangents": 10, "curves": 10, "profile_curves": 10}},
    {"op": "corridor_surface_add", "corridor": cor, "name": f"{cor} Top"},
    {"op": "sample_lines_create", "alignment": al, "group": grp, "stations": [40, 80, 120, 160], "left_width": 20, "right_width": 20},
    {"op": "profile_view_create", "alignment": al, "name": pv, "at": [ox, oy - 300]},
])

# gravity network along the road, shown in the profile view
lists = read("list_gravity_parts", quiet=True).get("partsLists", [])
plist = max(lists, key=lambda l: l.get("partFamilies") or 0) if lists else {}
key = plist.get("name") or plist.get("handle")
parts = read("list_gravity_parts", quiet=True, parts_list=key) if key else {}
pf = [f for f in parts.get("pipeFamilies", []) if f.get("sizes") and not any(w in f["family"].lower() for w in ("box", "rect", "ellip", "egg", "arch"))]
sf = [f for f in parts.get("structureFamilies", []) if f.get("sizes") and f.get("partType") == "StructJunction"]
NET = f"Net {tag}"
pipe_handle = None
HAVE_NET = bool(pf and sf)
if HAVE_NET:
    out = edit("fixture: gravity network in the profile view", [
        {"op": "pipe_network_create", "name": NET, "parts_list": key},
        {"op": "pipe_network_add", "network": NET,
         "structures": [{"id": "M1", "name": f"M1-{tag}", "at": [ox + 40, oy + 3, 10.8], "family": sf[0]["family"], "size_index": 0},
                        {"id": "M2", "name": f"M2-{tag}", "at": [ox + 140, oy + 3, 12.8], "family": sf[0]["family"], "size_index": 0}],
         "pipes": [{"name": f"P1-{tag}", "start": [ox + 40, oy + 3, 8.0], "end": [ox + 140, oy + 3, 8.6], "family": pf[0]["family"],
                    "size_index": 0, "start_structure": f"M1-{tag}", "end_structure": f"M2-{tag}"}]},
        {"op": "profile_view_add_parts", "profile_view": pv, "pipe_network": NET}])
    pipe_handle = next((c["handle"] for c in result(out, 1).get("created", []) if c.get("name") == f"P1-{tag}"), None)
else:
    note("no gravity families in the template; network parts of the overrides test skipped")


# ---------------------------------------------------------------- B: profile view overrides and hatch
def overrides_pack():
    o = read("get_profile_view_overrides", profile_view=pv)
    names = [r.get("name") for r in o.get("profiles", [])]
    check("overrides: both profiles listed", egp in names and fg in names, str(names))
    if HAVE_NET:
        check("overrides: the pipe is listed", any(r.get("name") == f"P1-{tag}" for r in o.get("pipes", [])), str(o.get("pipes"))[:200])
    styles = [s.get("name") for s in read("list_styles", quiet=True, kind="profile").get("styles", [])]
    other = next((s for s in styles if s), None)
    ops = {"op": "profile_view_overrides_set", "profile_view": pv, "profiles": [{"names": [egp], "draw": False}]}
    if other:
        ops["profiles"].append({"names": [fg], "style": other})
    if HAVE_NET:
        ops["pipes"] = [{"draw": False}]
        ops["structures"] = [{"names": [f"M1-{tag}"], "draw": False}]
    edit("profile_view_overrides_set", [ops])
    o = read("get_profile_view_overrides", profile_view=pv)
    row = {r.get("name"): r for r in o.get("profiles", [])}
    check("overrides: EG hidden in this view", row.get(egp, {}).get("draw") is False, str(row.get(egp)))
    if other:
        check("overrides: FG override style", row.get(fg, {}).get("overrideStyle") == other, str(row.get(fg)))
    if HAVE_NET:
        # Civil 3D drops a hidden network part from the view's override list.
        check("overrides: hidden pipe left the list", not any(r.get("name") == f"P1-{tag}" for r in o.get("pipes", [])), str(o.get("pipes"))[:200])
        st = {r.get("name"): r.get("draw") for r in o.get("structures", [])}
        check("overrides: M1 left the list, M2 still drawn", f"M1-{tag}" not in st and st.get(f"M2-{tag}") is True, str(st))
        edit("hidden parts shown again with profile_view_add_parts", [{"op": "profile_view_add_parts", "profile_view": pv, "pipe_network": NET}])
        o = read("get_profile_view_overrides", profile_view=pv, quiet=True)
        names_back = {r.get("name") for r in o.get("pipes", []) + o.get("structures", [])}
        check("overrides: pipe and M1 back in the view", {f"P1-{tag}", f"M1-{tag}"} <= names_back, str(names_back))
    edit("overrides back: style '' and draw true", [{"op": "profile_view_overrides_set", "profile_view": pv,
                                                     "profiles": [{"draw": True, "style": ""}]}])
    o = read("get_profile_view_overrides", profile_view=pv, quiet=True)
    check("overrides: reset", all(r.get("draw") is True and r.get("overrideStyle") is None for r in o.get("profiles", [])), str(o.get("profiles")))
    refused("overrides: unknown profile name", [{"op": "profile_view_overrides_set", "profile_view": pv,
                                                 "profiles": [{"names": ["NOPE"], "draw": False}]}], "NOPE")

    edit("profile_hatch_set add", [{"op": "profile_hatch_set", "profile_view": pv, "add": [{"name": f"Fill {tag}", "upper": fg, "lower": egp},
                                                                                         {"name": f"Cut {tag}", "upper": egp, "lower": fg}]}])
    o = read("get_profile_view_overrides", profile_view=pv)
    hs = {h.get("name"): h for h in o.get("hatchAreas", [])}
    check("hatch: two areas", f"Fill {tag}" in hs and f"Cut {tag}" in hs, str(list(hs)))
    crit = hs.get(f"Fill {tag}", {}).get("criteria", [])
    check("hatch: criteria name both profiles", {c.get("profile") for c in crit} >= {fg, egp}, str(crit))
    refused("hatch: duplicate name", [{"op": "profile_hatch_set", "profile_view": pv, "add": [{"name": f"Fill {tag}", "upper": fg, "lower": egp}]}], "already")
    edit("profile_hatch_set remove", [{"op": "profile_hatch_set", "profile_view": pv, "remove": [f"Cut {tag}"]}])
    o = read("get_profile_view_overrides", profile_view=pv, quiet=True)
    check("hatch: one left", [h.get("name") for h in o.get("hatchAreas", [])] == [f"Fill {tag}"], str(o.get("hatchAreas")))


# ---------------------------------------------------------------- B: label group members
def label_group_pack():
    out = edit("fixture: station labels every 50", [{"op": "alignment_labels_add", "alignment": al, "major_interval": 50}])
    gh = next((g.get("handle") for g in result(out).get("labelGroups", [])), None)
    if not gh:
        check("label group handle", False)
        return
    g = read("get_label_group", handle=gh)
    members = g.get("members", [])
    check("label group: 5 station labels (0-200)", g.get("labels") == 5, str(g.get("labels")))
    comps = (members[0].get("components") if members else []) or []
    edit("label_group_member_set hide #1", [{"op": "label_group_member_set", "handle": gh, "indexes": [1], "visible": False}])
    m = read("get_label_group", handle=gh, quiet=True).get("members", [])
    check("label group: #1 hidden, #0 shown", len(m) > 1 and m[1].get("visible") is False and m[0].get("visible") is True,
          str([x.get("visible") for x in m]))
    loc = members[2].get("location") if len(members) > 2 else None
    if loc and members[2].get("allows", {}).get("dragging") is not False:
        edit("label_group_member_set move #2", [{"op": "label_group_member_set", "handle": gh, "indexes": [2], "location": [loc[0], loc[1] + 6]}])
        m = read("get_label_group", handle=gh, quiet=True).get("members", [])
        check("label group: #2 moved 6 up", abs(m[2]["location"][1] - loc[1] - 6) < 0.01, str(m[2].get("location")))
    else:
        note("label group: style does not allow dragging", str(members[2:3]))
    if comps:
        edit("label_group_member_set text override", [{"op": "label_group_member_set", "handle": gh, "near": members[3]["location"],
                                                       "texts": [{"component": comps[0], "text": "MCP"}]}])
    else:
        note("label group: no text components listed")
    refused("label group: location for several labels", [{"op": "label_group_member_set", "handle": gh, "indexes": [0, 1], "location": [0, 0]}], "one")
    refused("label group: index out of range", [{"op": "label_group_member_set", "handle": gh, "indexes": [9], "visible": True}], "outside")
    edit("label_group_member_set reset all", [{"op": "label_group_member_set", "handle": gh, "all": True, "reset": "all", "visible": True}])
    m = read("get_label_group", handle=gh, quiet=True).get("members", [])
    check("label group: all visible again", all(x.get("visible") is True for x in m), str([x.get("visible") for x in m]))
    o = edit("label_set on a group points to label_group_member_set", [{"op": "label_set", "handle": gh, "rotation_deg": 10}], must=False, cap=600)
    check("label_set refuses a group with the hint", o.get("applied") is False and "label_group_member_set" in str(o.get("error")), str(o.get("error"))[:200])


# ---------------------------------------------------------------- B: surface operations, point file, point groups
def surface_pack():
    formats = read("list_point_file_formats", quiet=True).get("formats", [])
    fmt = next((f["name"] for f in formats if f["name"].upper().startswith("PENZD") and "comma" in f["name"].lower()), None)
    s = f"OPS {tag}"
    edit("fixture: surface from points", [{"op": "surface_create", "name": s,
                                           "points": [[ox + x, oy + 300 + y, 5 + 0.01 * x] for x in range(0, 101, 20) for y in range(0, 61, 20)]}])
    if fmt:
        pfile = OUT / f"v028_points_{tag}.csv"
        pfile.write_text("".join(f"{9000 + i},{ox + 10 + 20 * i},{oy + 330},{8 + i * 0.1},SPOT\n" for i in range(4)), encoding="ascii")
        out = edit("surface_definition_add point_file", [{"op": "surface_definition_add", "surface": s, "kind": "point_file",
                                                          "path": str(pfile), "format": fmt}])
        check("point_file: result", out.get("applied") is True, str(result(out))[:200])
    else:
        note("no PENZD comma point file format", str([f["name"] for f in formats][:8]))
    o = read("get_surface_operations", surface=s)
    ops = o.get("operations", [])
    check("surface operations listed (>= 2 with the point file)", len(ops) >= (2 if fmt else 1), str(ops))
    last = len(ops) - 1
    edit("surface_operations_set disable last", [{"op": "surface_operations_set", "surface": s, "disable": [last]}])
    o = read("get_surface_operations", surface=s, quiet=True).get("operations", [])
    check("surface op disabled", o and o[last].get("enabled") is False, str(o))
    if last >= 1:
        kind = o[last].get("kind")
        edit("surface_operations_set enable + move to top", [{"op": "surface_operations_set", "surface": s, "enable": [last],
                                                              "move": [{"index": last, "to": "top"}]}])
        o = read("get_surface_operations", surface=s, quiet=True).get("operations", [])
        check("surface op moved to the top and enabled", o and o[0].get("kind") == kind and o[0].get("enabled") is True, str(o))
        refused("surface op remove without confirm", [{"op": "surface_operations_set", "surface": s, "remove": [0]}], "confirm")
        edit("surface_operations_set remove", [{"op": "surface_operations_set", "surface": s, "remove": [0], "confirm": True}])
        o2 = read("get_surface_operations", surface=s, quiet=True).get("operations", [])
        check("surface op removed", len(o2) == len(o) - 1, str(o2))
    refused("surface op index out of range", [{"op": "surface_operations_set", "surface": s, "disable": [99]}], "outside")

    edit("fixture: COGO points MH / TR", [{"op": "cogo_points_add", "points": [
        {"x": ox + 5, "y": oy + 500, "z": 10, "description": f"MH{tag}A"}, {"x": ox + 15, "y": oy + 500, "z": 20, "description": f"MH{tag}B"},
        {"x": ox + 25, "y": oy + 500, "z": 30, "description": f"TR{tag}"}]}])
    out = edit("point_group_create custom_query", [{"op": "point_group_create", "name": f"CQ {tag}",
                                                    "custom_query": f"(RawDescription='MH{tag}*') AND (PointElevation>15)"}])
    check("custom query: 1 point (MH above 15)", result(out).get("points") == 1, str(result(out)))
    out = edit("point_group_create point_groups", [
        {"op": "point_group_create", "name": f"TR {tag}", "include_raw_descriptions": f"TR{tag}"},
        {"op": "point_group_create", "name": f"ALL {tag}", "point_groups": [f"CQ {tag}", f"TR {tag}"]}])
    check("group of groups: 2 points", result(out, 1).get("points") == 2, str(result(out, 1)))
    refused("custom_query with a standard filter", [{"op": "point_group_create", "name": f"X {tag}", "custom_query": "(PointElevation>1)",
                                                     "include_raw_descriptions": "MH*"}], "custom_query")
    refused("group including itself", [{"op": "point_group_create", "name": f"TR {tag}", "point_groups": [f"TR {tag}"],
                                        "if_exists": "replace"}], "itself")


# ---------------------------------------------------------------- A: corridors
def corridor_pack():
    asms = read("list_assemblies", quiet=True).get("assemblies", [])
    subs = next((a.get("subassemblies", []) for a in asms if a.get("name") == asm), [])
    right = next((s.split(" (")[0] for s in subs if s and s.endswith("(Right)")), None)
    check("fixture: right lane subassembly found", right is not None, str(subs))
    regs = read("get_corridor_regions", corridor=cor)
    check("regions read", regs.get("baselines") and regs["baselines"][0].get("regions"), str(regs)[:200])
    if right:
        out = edit("corridor_transitions_set: lane 3.5 -> 5.0 over 50-150", [{"op": "corridor_transitions_set", "corridor": cor, "sets": [
            {"name": f"Widen {tag}", "subassembly": right, "comment": "MCP test", "transitions": [
                {"parameter": "Width", "start_station": 50, "end_station": 150, "start_value": 3.5, "end_value": 5.0, "type": "linear"}]}]}], must=False)
        check("transitions set applied", out.get("applied") is True, str(out.get("error"))[:300])
        t = read("get_corridor_transitions", corridor=cor)
        sets = (t.get("baselines") or [{}])[0].get("transitionSets", [])
        row = next((s for s in sets if s.get("name") == f"Widen {tag}"), {})
        tr = (row.get("transitions") or [{}])[0]
        check("transition read back", tr.get("parameter") and tr.get("startStation") == 50 and tr.get("endStation") == 150, str(row))
        sec = read("get_corridor_section", quiet=True, corridor=cor, station=150)
        note("section at 150 after widening", str(sec)[:300])
        csv = OUT / f"v028_transitions_{tag}.csv"
        edit("transitions export CSV", [{"op": "corridor_transitions_set", "corridor": cor, "export_csv": str(csv)}])
        check("transitions CSV written", csv.exists() and csv.stat().st_size > 0, str(csv))
        edit("transitions remove the set", [{"op": "corridor_transitions_set", "corridor": cor, "remove": [f"Widen {tag}"]}])
        t = read("get_corridor_transitions", corridor=cor, quiet=True)
        check("transition set removed", not (t.get("baselines") or [{}])[0].get("transitionSets"), str(t)[:200])
        if csv.exists():
            out = edit("transitions import CSV", [{"op": "corridor_transitions_set", "corridor": cor, "import_csv": str(csv)}], must=False)
            t = read("get_corridor_transitions", corridor=cor, quiet=True)
            check("transitions back from the CSV", out.get("applied") is True and (t.get("baselines") or [{}])[0].get("transitionSets"),
                  str(out.get("error") or t)[:300])
        refused("transition end before start", [{"op": "corridor_transitions_set", "corridor": cor, "sets": [
            {"name": "Bad", "subassembly": right, "transitions": [{"parameter": "Width", "start_station": 150, "end_station": 50,
                                                                    "start_value": 3.5, "end_value": 4}]}]}], "after")

    # regions: split, extra stations, clear, match, overrides
    edit("regions: split at 100 + extra stations on RG-1", [
        {"op": "corridor_region_edit", "corridor": cor, "region": "RG-1", "split_at": 100},
        {"op": "corridor_region_edit", "corridor": cor, "region": "RG-1", "add_stations": [33.3, 66.6]}])
    regs = read("get_corridor_regions", corridor=cor)
    rl = regs["baselines"][0]["regions"]
    names = [r["name"] for r in rl]
    first = next((r for r in rl if r["name"] == "RG-1"), {})
    check("regions: two after the split", len(rl) == 2, str(names))
    check("regions: extra stations on RG-1", {33.3, 66.6} <= set(first.get("additionalStations") or []), str(first.get("additionalStations")))
    second = next((n for n in names if n != "RG-1"), None)
    edit("regions: clear stations", [{"op": "corridor_region_edit", "corridor": cor, "region": "RG-1", "clear_stations": True}])
    rl = read("get_corridor_regions", corridor=cor, quiet=True)["baselines"][0]["regions"]
    check("regions: extra stations cleared", not next(r for r in rl if r["name"] == "RG-1").get("additionalStations"), str(rl))
    if second:
        edit("regions: second matches RG-1 frequency", [{"op": "corridor_region_edit", "corridor": cor, "region": "RG-1",
                                                          "frequency": {"tangents": 5}},
                                                         {"op": "corridor_region_edit", "corridor": cor, "region": second,
                                                          "match_from": "RG-1", "match_option": "frequency"}])
        rl = read("get_corridor_regions", corridor=cor, quiet=True)["baselines"][0]["regions"]
        r2 = next(r for r in rl if r["name"] == second)
        check("regions: matched frequency (about 5 m stations over 100 m)", (r2.get("frequencyStations") or 0) >= 20, str(r2))
        refused("regions: match itself", [{"op": "corridor_region_edit", "corridor": cor, "region": second, "match_from": second}], "itself")
    refused("regions: remove an override that does not exist", [{"op": "corridor_region_edit", "corridor": cor, "region": "RG-1",
                                                                 "remove_overridden": [10]}], "overridden")

    codes = read("get_corridor_codes", corridor=cor)
    check("codes: ETW among feature-line codes", any(f.get("code") == "ETW" for f in codes.get("featureLineCodes", [])), str(codes)[:300])
    check("codes: link code Top", "Top" in (codes.get("linkCodes") or []), str(codes.get("linkCodes")))
    refused("pay items on a code without a pay item file", [{"op": "pay_items_set", "corridor_codes": [
        {"corridor": cor, "code": "ETW", "pay_items": [f"PI-{tag}"]}]}], "pay item file")

    # feature-line baseline: a second corridor that follows a feature line
    fl = f"FL {tag}"
    out = edit("fixture: feature line + second corridor", [
        {"op": "feature_line_create", "name": fl, "points": [[ox, oy + 150, 10], [ox + 100, oy + 160, 11], [ox + 200, oy + 150, 12]]},
        {"op": "alignment_create", "name": f"AL2 {tag}", "points": [[ox, oy + 200], [ox + 200, oy + 200]]},
        {"op": "profile_create", "alignment": f"AL2 {tag}", "name": f"AL2 {tag} FG", "pvis": [[0, 10], [200, 12]]},
        {"op": "corridor_create", "name": f"COR2 {tag}", "alignment": f"AL2 {tag}", "profile": f"AL2 {tag} FG", "assembly": asm}])
    flh = result(out).get("handle")
    if flh:
        out = edit("corridor_baseline_set feature line", [{"op": "corridor_baseline_set", "corridor": f"COR2 {tag}", "feature_line": flh}], must=False)
        regs = read("get_corridor_regions", corridor=f"COR2 {tag}", quiet=True)
        check("baseline now feature-line based", out.get("applied") is True and regs["baselines"][0].get("featureLineBased") is True,
              str(out.get("error") or regs)[:300])
    else:
        check("feature line handle", False, str(result(out)))
    refused("baseline_set with a non feature line", [{"op": "corridor_baseline_set", "corridor": f"COR2 {tag}",
                                                       "feature_line": read("list_alignments", quiet=True).get("alignments", [{}])[0].get("handle", "1")}],
            "feature line")


# ---------------------------------------------------------------- A: pay items, quantities, section views, views
def quantity_pack():
    if pipe_handle:
        edit("pay_items_set add two", [{"op": "pay_items_set", "handles": [pipe_handle], "add": [f"A-{tag}", f"B-{tag}"]}])
        edit("pay_items_set remove one", [{"op": "pay_items_set", "handles": [pipe_handle], "remove": [f"A-{tag}"]}])
        p = read("get_pay_items", handles=[pipe_handle])
        check("pay items: B left on the pipe", (p.get("objects") or [{}])[0].get("payItems") == [f"B-{tag}"], str(p))
        edit("pay_items_set clear", [{"op": "pay_items_set", "handles": [pipe_handle], "clear": True}])
        p = read("get_pay_items", handles=[pipe_handle], quiet=True)
        check("pay items cleared", (p.get("objects") or [{}])[0].get("payItems") == [], str(p))
    refused("pay_items_set add without handles", [{"op": "pay_items_set", "add": ["X"]}], "handles")
    roots = [r"C:\ProgramData\Autodesk\C3D 2027", r"C:\ProgramData\Autodesk\C3D 2025", r"C:\ProgramData\Autodesk\C3D 2024"]
    pay = [f for r in roots for f in glob.glob(os.path.join(r, "**", "*Pay Item*", "**", "*.csv"), recursive=True)]
    if pay:
        out = edit("pay item file open (shipped CSV)", [{"op": "pay_items_set", "pay_item_file": {"path": pay[0], "format": "csv"}}])
        first = None
        for line in Path(pay[0]).read_text(encoding="utf-8", errors="replace").splitlines()[1:]:   # row 1 is the header
            cell = line.split(",")[0].strip().strip('"')
            if cell and any(ch.isdigit() for ch in cell):
                first = cell     # CSI ids contain spaces, e.g. '31 05 16.00.1'
                break
        if first:
            edit(f"pay_items_set on corridor code ETW ({first})", [{"op": "pay_items_set", "corridor_codes": [
                {"corridor": cor, "code": "ETW", "pay_items": [first]}]}])
            codes = read("get_corridor_codes", corridor=cor, quiet=True)
            etw = next((f for f in codes.get("featureLineCodes", []) if f.get("code") == "ETW"), {})
            check("codes: ETW pay item read back", first in (etw.get("payItems") or []), str(etw))
        else:
            note("no pay item id found in the CSV", pay[0])
    else:
        note("no shipped pay item CSV found under ProgramData")

    edit("fixture: material list EG vs corridor top + section views", [
        {"op": "material_list_create", "alignment": al, "group": grp, "name": f"EW {tag}", "materials": [
            {"name": "Earthwork", "items": [{"surface": eg, "condition": "base"}, {"surface": f"{cor} Top", "condition": "compare"}]}]},
        {"op": "section_views_create", "alignment": al, "group": grp, "at": [ox, oy - 900]}])
    xsl = [f for r in roots + [r"C:\Program Files\Autodesk"] for f in glob.glob(os.path.join(r, "**", "*.xsl"), recursive=True)
           if any(w in os.path.basename(f).lower() for w in ("earthwork", "material", "volume"))]
    if xsl:
        rep = OUT / f"v028_quantities_{tag}.html"
        out = edit("quantity_report", [{"op": "quantity_report", "alignment": al, "group": grp, "material_list": f"EW {tag}",
                                        "path": str(rep), "stylesheet": xsl[0]}], must=False)
        check("quantity report written", out.get("applied") is True and rep.exists() and rep.stat().st_size > 0,
              f"{xsl[0]} {str(out.get('error'))[:200]}")
    else:
        note("no material / earthwork .xsl found; quantity_report not run")
    refused("quantity_report unknown list", [{"op": "quantity_report", "alignment": al, "group": grp, "material_list": "NOPE",
                                              "path": str(OUT / "x.html"), "stylesheet": str(OUT / "x.xsl")}], "NOPE")

    refused("section_view_group_set without a group", [{"op": "section_view_group_set", "alignment": al, "group": grp, "update_layout": True}], "create_at")
    out = edit("section_view_group_set create", [{"op": "section_view_group_set", "alignment": al, "group": grp, "create_at": [ox + 600, oy - 1500]}])
    check("section view group created", any(d.startswith("created group") for d in result(out).get("done", [])), str(result(out))[:300])
    out = edit("section_view_group_set label set + update layout", [{"op": "section_view_group_set", "alignment": al, "group": grp,
                                                                     "label_sets": [{"source": eg}], "update_layout": True}], must=False)
    check("section view group updated", out.get("applied") is True and "layout updated" in result(out).get("done", []), str(out.get("error") or result(out))[:300])
    out = edit("section_view_group_set plot style Standard", [{"op": "section_view_group_set", "alignment": al, "group": grp,
                                                               "plot_style": "Standard"}], must=False, cap=800)
    note("group plot style 'Standard'", str(out.get("error") or result(out))[:300])
    refused("section_view_group_set nothing asked", [{"op": "section_view_group_set", "alignment": al, "group": grp}], "give")

    out = edit("profile_views_stacked_create 3", [{"op": "profile_views_stacked_create", "alignment": al, "at": [ox + 600, oy - 300], "gap": 20}])
    check("stacked: 3 views", len(result(out).get("views", [])) == 3, str(result(out))[:300])
    out = edit("superelevation_view_create", [{"op": "superelevation_view_create", "alignment": al, "at": [ox + 1200, oy - 300]}], must=False, cap=800)
    note("superelevation view on a straight alignment (no superelevation data)",
         f"applied={out.get('applied')} {str(out.get('error') or result(out))[:250]}")


for fn in (overrides_pack, label_group_pack, surface_pack, corridor_pack, quantity_pack):
    print(f"\n######## {fn.__name__}", flush=True)
    try:
        fn()
    except Exception as exc:     # noqa: BLE001
        check(f"{fn.__name__} crashed", False, repr(exc)[:300])

passed = sum(v == "PASS" for v in RESULTS.values())
failed = [k for k, v in RESULTS.items() if v == "FAIL"]
print(f"\n{passed} / {passed + len(failed)} passed" + (f"; FAILED: {failed}" if failed else "; ALL PASS"), flush=True)
