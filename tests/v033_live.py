"""Live test of 0.33 (run_v033.bat): assembly_edit (parameters, insert, mirror, replace, remove), list_assemblies
parameters, assembly_import from a DWG, corridor_overrides_set + get_corridor_parameters, surface_set build options,
corridor_region_edit frequency switches, corridor_surface_set codes / overhang, property_set additions, read_batch.

Run it in a NEW unsaved METRIC drawing (DrawingN from the metric template, after MCPALLOW). It builds its own fixture,
writes one copy of the drawing to tests\\results\\v033_src_*.dwg (the import source) and saves nothing else.
Output: tests\\results\\v033.txt.
"""
import json
import sys
import time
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
ox, oy = 80000.0, 80000.0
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


def near(a, b, tol=0.01):
    try:
        return abs(float(a) - float(b)) <= tol
    except (TypeError, ValueError):
        return False


# ---------------------------------------------------------------- fixture: terrain, road, corridor
EG, AL, COR, ASM = f"EG {tag}", f"AL {tag}", f"COR {tag}", f"ASM {tag}"
grid = [[ox + i * 20, oy + j * 20, 10 + 0.02 * i * 20] for i in range(-1, 13) for j in range(-9, 10)]
edit("fixture: terrain, road, corridor", [
    {"op": "surface_create", "name": EG, "points": grid},
    {"op": "alignment_create", "name": AL, "points": [[ox, oy], [ox + 200, oy]]},
    {"op": "profile_create", "alignment": AL, "name": f"{AL} FG", "pvis": [[0, 10.5], [100, 13.0], [200, 12.0]]},
    {"op": "assembly_create", "name": ASM, "at": [ox, oy - 400], "subassemblies": [
        {"class": "LaneSuperelevationAOR", "side": "Right", "name": f"LaneR {tag}"},
        {"class": "LaneSuperelevationAOR", "side": "Left", "name": f"LaneL {tag}"}]},
    {"op": "corridor_create", "name": COR, "alignment": AL, "profile": f"{AL} FG", "assembly": ASM},
    {"op": "corridor_region_edit", "corridor": COR, "region": "RG-1", "frequency": {"tangents": 10, "curves": 10, "profile_curves": 10}},
    {"op": "corridor_surface_add", "corridor": COR, "name": f"{COR} Top"},
])


def width_key(params):
    """The lane width parameter of LaneSuperelevationAOR (key 'Width' in current releases)."""
    for p in params:
        if str(p.get("key", "")).lower() == "width":
            return p
    return next((p for p in params if "width" in (str(p.get("key")) + str(p.get("name"))).lower() and p.get("type") == "double"), None)


def assemblies():
    la = read("list_assemblies", assembly=ASM, parameters=True)
    subs = (la.get("assemblies") or [{}])[0].get("subassemblies") or []
    check("list_assemblies parameters lists both lanes with parameters", len(subs) == 2 and all(s.get("parameters") for s in subs), str(subs)[:300])
    w = width_key(subs[0].get("parameters") or []) if subs else None
    note("lane width parameter", str(w))
    if not w:
        check("lane width parameter found", False)
        return
    out = edit("assembly_edit lane width 5.0 (rebuild corridors)", [
        {"op": "assembly_edit", "assembly": ASM, "parameters": [{"subassembly": f"LaneR {tag}", "values": {w["key"]: 5.0}}],
         "rebuild_corridors": True}])
    r = result(out)
    row = ((r.get("done") or [{}])[0].get("parameters") or [{}])[0]
    check("width read back 5.0", near(row.get("after"), 5.0), str(row))
    check("the corridor using it was rebuilt", COR in (r.get("rebuiltCorridors") or []), str(r.get("rebuiltCorridors")))
    sec = read("get_corridor_section", quiet=True, corridor=COR, station=50, codes=["ETW"])
    offs = sorted(p.get("offset") for p in (sec.get("points") or []) if "ETW" in (p.get("codes") or []))
    check("parameter names resolved from resource numbers", not str(w.get("name", "")).isdigit(), str(w))
    check("corridor ETW right at 5.0 after the rebuild", any(near(o, 5.0, 0.02) for o in offs), str(offs))

    out = edit("assembly_edit insert shoulder after the right lane, mirror it", [
        {"op": "assembly_edit", "assembly": ASM, "insert": [{"class": "BasicShoulder", "name": f"ShR {tag}", "side": "Right",
                                                             "after": f"LaneR {tag}"}]},
        {"op": "assembly_edit", "assembly": ASM, "mirror": [f"ShR {tag}"]}])
    la = read("list_assemblies", quiet=True, assembly=ASM)
    names = (la.get("assemblies") or [{}])[0].get("subassemblies") or []
    check("insert + mirror give 4 subassemblies", len(names) == 4, str(names))
    out = edit("assembly_edit replace the left lane with a BasicLane", [
        {"op": "assembly_edit", "assembly": ASM, "replace": [{"subassembly": f"LaneL {tag}", "class": "BasicLane", "name": f"BL {tag}"}]}],
        must=False)
    note("replace", str(result(out) or out.get("error"))[:400])
    la = read("list_assemblies", quiet=True, assembly=ASM)
    names = (la.get("assemblies") or [{}])[0].get("subassemblies") or []
    check("replace: BasicLane is in the assembly", any(f"BL {tag}" in str(n) for n in names), str(names))
    check("replace: BasicLane kept the Left side", f"BL {tag} (Left)" in names, str(names))
    note("subassemblies after replace", str(names))
    victim = next((str(n).rsplit(" (", 1)[0] for n in names if "ShR" in str(n) and "Left" in str(n)), None)
    if victim:
        edit("assembly_edit remove the mirrored shoulder", [{"op": "assembly_edit", "assembly": ASM, "remove": [victim]}])
        la = read("list_assemblies", quiet=True, assembly=ASM)
        after = (la.get("assemblies") or [{}])[0].get("subassemblies") or []
        check("remove: one subassembly fewer", len(after) == len(names) - 1, str(after))
    else:
        check("mirrored shoulder found (left side)", False, str(names))
    edit("corridor rebuild after the assembly changes", [{"op": "corridor_rebuild", "name": COR}], must=False)

    # import: write this drawing to a copy, import its assembly back under another name
    src = OUT / f"v033_src_{tag}.dwg"
    edit("drawing copy as the import source", [{"op": "drawing_save", "path": str(src), "copy": True}])
    time.sleep(1)
    out = edit("assembly_import from the copy", [{"op": "assembly_import", "name": f"IMP {tag}", "path": str(src), "source": ASM,
                                                  "at": [ox + 100, oy - 400]}])
    subs = (result(out).get("summary") or {}).get("subassemblies") or []
    check("imported assembly has subassemblies", len(subs) >= 3, str(subs)[:300])
    out = edit("assembly_import if_exists skip", [{"op": "assembly_import", "name": f"IMP {tag}", "path": str(src), "source": ASM,
                                                   "at": [ox + 100, oy - 400], "if_exists": "skip"}])
    check("second import skipped", "skipped" in result(out), str(result(out))[:200])
    out = edit("assembly_import unknown source is refused", [{"op": "assembly_import", "name": f"IMP2 {tag}", "path": str(src),
                                                              "source": "NO SUCH", "at": [ox, oy - 500]}], must=False)
    check("unknown source refused with the list", out.get("applied") is False and ASM in str(out.get("error")), str(out.get("error"))[:300])
    try:
        src.unlink()
    except OSError:
        pass


def overrides():
    gp = read("get_corridor_parameters", corridor=COR, station=100, subassembly=f"LaneR {tag}")
    prms = ((gp.get("subassemblies") or [{}])[0]).get("parameters") or []
    w = width_key([{"key": p.get("key"), "name": p.get("name"), "type": "double" if p.get("type") == "Double" else p.get("type")} for p in prms])
    check("get_corridor_parameters lists the lane parameters at 100", bool(prms) and near(gp.get("station"), 100), str(gp)[:300])
    if not w:
        check("width key at the station", False)
        return
    out = edit("corridor_overrides_set width 6.5 at 100 and 110", [
        {"op": "corridor_overrides_set", "corridor": COR, "subassembly": f"LaneR {tag}", "stations": [100, 110], "values": {w["key"]: 6.5}}])
    check("two stations changed", result(out).get("stations") == 2, str(result(out))[:400])
    check("both stations updated", all(r.get("updated") is True for r in result(out).get("results") or [{}]), str(result(out).get("results"))[:300])
    gp = read("get_corridor_parameters", quiet=True, corridor=COR, station=100, subassembly=f"LaneR {tag}", overridden_only=True)
    row = next((p for p in ((gp.get("subassemblies") or [{}])[0].get("parameters") or []) if p.get("key") == w["key"]), {})
    check("width overridden at 100 = 6.5", row.get("overridden") is True and near(row.get("value"), 6.5), str(row))
    sec = read("get_corridor_section", quiet=True, corridor=COR, station=100, codes=["ETW"])
    offs = sorted(p.get("offset") for p in (sec.get("points") or []) if "ETW" in (p.get("codes") or []))
    check("section at 100 has ETW at 6.5", any(near(o, 6.5, 0.02) for o in offs), str(offs))
    sec = read("get_corridor_section", quiet=True, corridor=COR, station=50, codes=["ETW"])
    offs = sorted(p.get("offset") for p in (sec.get("points") or []) if "ETW" in (p.get("codes") or []))
    check("section at 50 is not overridden (no 6.5)", not any(near(o, 6.5, 0.02) for o in offs), str(offs))
    out = edit("corridor_overrides_set off-station is refused", [
        {"op": "corridor_overrides_set", "corridor": COR, "subassembly": f"LaneR {tag}", "stations": [103.3], "values": {w["key"]: 7}}], must=False)
    check("103.3 refused (not a frequency station)", out.get("applied") is False and "nearest" in str(out.get("error")), str(out.get("error"))[:200])
    edit("corridor_overrides_set clear all in 90-120", [
        {"op": "corridor_overrides_set", "corridor": COR, "subassembly": f"LaneR {tag}", "station_range": [90, 120], "clear": True}])
    gp = read("get_corridor_parameters", quiet=True, corridor=COR, station=100, subassembly=f"LaneR {tag}", overridden_only=True)
    left = (gp.get("subassemblies") or [{}])[0].get("parameters") or []
    check("no overrides left at 100", len(left) == 0, str(left)[:300])


def surface():
    S = f"SPIKE {tag}"
    # two 6 x 6 grids (10 m) 70 m apart: the triangles bridging the gap have edges over 15 m, the grid triangles do not
    pts = [[ox + 400 + i * 10, oy + j * 10, 5.0 + 0.01 * i] for i in range(6) for j in range(6)]
    pts += [[ox + 520 + i * 10, oy + j * 10, 6.0 + 0.01 * j] for i in range(6) for j in range(6)]
    edit("surface of two grids with a gap", [{"op": "surface_create", "name": S, "points": pts}])
    vs = read("tin_vertices", quiet=True, surface=S, polygon=[[ox + 350, oy - 50], [ox + 650, oy - 50], [ox + 650, oy + 100], [ox + 350, oy + 100]])
    note("TIN vertices of the gap surface (72 expected)", str(vs.get("total") or vs.get("count") or len(vs.get("vertices") or [])))
    win = [[ox + 350, oy - 50], [ox + 800, oy + 400]]
    before = read("tin_triangles", quiet=True, surface=S, window=win, limit=500)
    n0 = before.get("total") or 0
    out = edit("surface_set max triangle length 15, max angle 170", [
        {"op": "surface_set", "surface": S, "max_triangle_length": 15, "max_angle": 170}])
    r = result(out)
    note("surface_set rows", str(r.get("changed"))[:600] + " in transaction: " + str(r.get("trianglesInTransaction")))
    after = read("tin_triangles", quiet=True, surface=S, window=win, limit=500)
    n1 = after.get("total") or 0
    check("long triangles gone (fewer triangles)", 0 < n1 < n0, f"{n0} -> {n1}")
    row = next((x for x in (r.get("changed") or []) if x.get("setting") == "max_angle (deg)"), {})
    check("max angle reads back 170 deg", near(row.get("after"), 170, 0.01), str(row))
    raw = next((x for x in (r.get("changed") or []) if "stored" in x.get("setting", "")), {})
    note("max angle as stored (radians if ~2.97, degrees if 170)", str(raw))
    out = edit("surface_set limits off again, exclude below 0", [
        {"op": "surface_set", "surface": S, "max_triangle_length": False, "max_angle": False, "exclude_below": 0}])
    again = read("tin_triangles", quiet=True, surface=S, window=win, limit=500)
    check("limit off: triangles back", again.get("total") == n0, f"{n0} vs {again.get('total')}")
    out = edit("surface_set lock", [{"op": "surface_set", "surface": S, "lock": True}])
    check("locked, so not rebuilt", result(out).get("rebuilt") is False, str(result(out))[:300])
    out = edit("unlock through property_set", [{"op": "property_set", "handle": result(out).get("handle") or "", "properties": {"lock": False}}])
    check("property_set lock false read back", (result(out).get("changed") or [{}])[0].get("after") is False, str(result(out))[:300])


def corridor_settings():
    out = edit("frequency switches", [{"op": "corridor_region_edit", "corridor": COR, "region": "RG-1", "frequency": {
        "at_profile_high_low": True, "at_horizontal_geometry": True, "curve_option": "by_curvature", "mod_curves": 0.05}}])
    f = result(out).get("frequency") or {}
    check("frequency read back", f.get("at_profile_high_low") is True and f.get("curve_option") == "CurveByCurvature"
          and near(f.get("mod_curves"), 0.05, 0.001), str(f))
    out = edit("corridor surface: link code add / breakline / overhang / remove", [
        {"op": "corridor_surface_set", "corridor": COR, "surface": f"{COR} Top", "add_link_codes": [{"code": "Datum", "breakline": False}],
         "link_breaklines": {"Top": True}, "overhang_correction": "top_links", "rebuild": False},
        {"op": "corridor_surface_set", "corridor": COR, "surface": f"{COR} Top", "remove_link_codes": ["Datum"]}])
    r0, r1 = result(out, 0), result(out, 1)
    codes0 = {c.get("code"): c.get("breakline") for c in (r0.get("linkCodes") or [])}
    check("Datum added, Top is a breakline", "Datum" in codes0 and codes0.get("Top") is True, str(codes0))
    check("Datum removed again", "Datum" not in {c.get("code") for c in (r1.get("linkCodes") or [])}, str(r1.get("linkCodes")))
    out = edit("corridor surface: unknown link code refused", [
        {"op": "corridor_surface_set", "corridor": COR, "surface": f"{COR} Top", "remove_link_codes": ["NOPE"]}], must=False)
    check("unknown link code refused", out.get("applied") is False and "Top" in str(out.get("error")), str(out.get("error"))[:200])


def properties():
    NET = f"NET {tag}"
    edit("gravity network", [{"op": "pipe_network_create", "name": NET}])
    nets = read("list_pipe_networks", quiet=True)
    h = next((n.get("handle") for n in (nets.get("pipeNetworks") or []) if n.get("name") == NET), None)
    out = edit("property_set network name templates", [{"op": "property_set", "handle": h or "", "properties": {
        "pipe_name_template": "P-(<[Next Counter(CP)]>)", "structure_name_template": "MH-(<[Next Counter(CP)]>)"}}])
    rows = result(out).get("changed") or []
    check("templates read back", any(r.get("after") == "P-(<[Next Counter(CP)]>)" for r in rows), str(rows)[:300])
    als = read("list_alignments", quiet=True)
    ha = next((a.get("handle") for a in (als.get("alignments") or []) if a.get("name") == AL), None)
    out = edit("property_set alignment design check flag", [{"op": "property_set", "handle": ha or "", "properties": {"use_design_check_set": False}}])
    check("use_design_check_set read back false", (result(out).get("changed") or [{}])[0].get("after") is False, str(result(out))[:300])


def batch():
    import server   # noqa: PLC0415 - the server module talks to the same bridge
    out = server._dispatch("read_batch", {"reads": [{"action": "get_drawing_info"}, {"action": "list_alignments"},
                                                    {"action": "list_surfaces"}, {"action": "get_corridor_parameters",
                                                                                  "params": {"corridor": "NO SUCH", "station": 0}}],
                                          "target": TARGET}, True, False)
    show("read_batch", {"count": out.get("count"), "failed": out.get("failed"),
                        "oks": [r.get("ok") for r in out.get("results") or []]})
    check("read_batch: 3 ok, 1 error in place", out.get("count") == 4 and out.get("failed") == 1
          and [r.get("ok") for r in out["results"]] == [True, True, True, False], str(out)[:300])


run(assemblies)
run(overrides)
run(surface)
run(corridor_settings)
run(properties)
run(batch)

print("\n===== summary")
fails = [k for k, v in RESULTS.items() if v == "FAIL"]
for k, v in RESULTS.items():
    print(f"{v:5} {k}")
print("\nALL PASS" if not fails else f"\n{len(fails)} FAILED")
