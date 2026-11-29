"""Live test of 0.25 (run_v025.bat): #8 model_compare, #6 band_table_refresh, #19 qa_checks, and the small API
closures (structure_resize to levels, batch TIN deletes, profile_view_point, alignment_cross_slope).

Run it in a NEW unsaved METRIC drawing (DrawingN from the metric template, after MCPALLOW): it imports the SewerGEMS
sample from ..\\sewer network\\. Nothing is saved. Output: tests\\results\\v025.txt
"""
import json
import sys
import uuid
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "server"))
import model_compare  # noqa: E402
import qa  # noqa: E402
import sewergems  # noqa: E402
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
ox, oy = 60000.0, 60000.0
FOLDER = Path(__file__).resolve().parent.parent.parent / "sewer network"
SRC = {"path": str(FOLDER / "Full output from sewergems.xlsx"), "rename_csv": str(FOLDER / "Output Of Lisp.csv")}
NET = f"V025-{tag}"


def check(title, ok, detail=""):
    RESULTS[title] = "PASS" if ok else "FAIL"
    print(f"{RESULTS[title]:5} {title} {detail}", flush=True)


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


def edit(title, ops, must=True):
    try:
        out = call("edit", {"operations": ops, "target": TARGET, "request_id": str(uuid.uuid4())}, timeout=EDIT_TIMEOUT)
    except Exception as exc:     # noqa: BLE001
        out = {"applied": False, "exception": str(exc)}
    show("edit: " + title, out)
    if must:
        check(title, out.get("applied") is True, str(out.get("error") or out.get("exception") or ""))
    return out


def result(out, i=0):
    try:
        return out["results"][i]["result"]
    except (KeyError, IndexError, TypeError):
        return {}


def compare():
    return model_compare.compare({"model": "sewergems", **SRC, "network": NET, "target": TARGET})


# ---------------------------------------------------------------- fixture: the SewerGEMS sample
built = sewergems.build({**SRC, "network": NET, "target": TARGET, "request_id": str(uuid.uuid4()),
                         "profile_views_at": [ox, oy]})
show("sewergems_import", built, 1500)
check("fixture: SewerGEMS sample imported", built.get("built") is True, str(built.get("error") or built.get("problems") or ""))
if not built.get("built"):
    sys.exit(1)
LINE = built["lines"][0]["name"]
structures = read("list_structures", quiet=True, network_name=NET, limit=500)["structures"]


# ---------------------------------------------------------------- #8
def compare_8():
    out = show("model_compare after the import", compare(), 3000)
    check("#8 fresh import: no differences", out.get("identical") is True, str(out.get("differencesByField")))
    check("#8 every part matched by its tag", out.get("matched", {}).get("byName") == 0 and out["matched"]["byTag"] > 0, str(out.get("matched")))
    mh = next(s for s in structures if s["connectedPipes"] == 2)
    new_sump = round(mh["sumpElevation"] - 0.25, 3)
    o = edit("small: structure_resize to levels (sump -0.25 m)", [{"op": "structure_resize", "structure": mh["handle"], "sump": new_sump}], must=False)
    r = (result(o).get("structures") or [{}])[0]
    check("small: structure_resize levels mode applied", o.get("applied") is True and r.get("mode") == "levels", str(o.get("error") or r))
    if o.get("applied"):
        check("small: sump at the new level", abs((r.get("after") or {}).get("sump", 0) - new_sump) < 0.002, str(r.get("after")))
        out = show("model_compare after the resize", compare(), 3000)
        hit = [d for d in out.get("differences", []) if d["field"] == "sump" and d.get("handle") == mh["handle"]]
        check("#8 the changed sump is reported, with delta -0.25", len(hit) == 1 and abs(hit[0].get("delta", 0) + 0.25) < 0.002, str(hit))


def compare_8_erase():
    """After the band tests: erasing a pipe breaks its line's trace."""
    p = read("list_pipes", quiet=True, network_name=NET, limit=500)["pipes"][0]
    edit("#8 erase one pipe", [{"op": "entity_erase", "handles": [p["handle"]]}])
    out = compare()
    check("#8 the erased pipe is only in the model", any(r["kind"] == "pipe" for r in out.get("onlyInModel", [])), str(out.get("onlyInModel")))


# ---------------------------------------------------------------- #6
def band_6():
    src = f"band table: {NET}"
    before = read("get_source_tags", quiet=True, source=src, source_id=LINE, limit=20000)
    check("#6 the import tagged the band table", before.get("total", 0) > 20, str(before.get("total")))
    mh = next(s for s in read("list_structures", quiet=True, network_name=NET, limit=500)["structures"] if s["connectedPipes"] >= 1)
    edit("#6 raise a manhole rim by 0.4 m", [{"op": "structure_resize", "structure": mh["handle"], "rim": round(mh["rimElevation"] + 0.4, 3)}], must=False)
    refresh = {"line": LINE, "network": NET, "target": TARGET, "request_id": str(uuid.uuid4())}
    out = show("band_table_refresh (tagged)", sewergems.band_refresh(refresh), 2500)
    check("#6 refresh applied", out.get("built") is True, str(out.get("error") or ""))
    check("#6 old table found by tag and erased", out.get("oldTableFoundBy") == "tag" and out.get("erased") == before.get("total"),
          f"{out.get('oldTableFoundBy')} {out.get('erased')} vs {before.get('total')}")
    after = read("get_source_tags", quiet=True, source=src, source_id=LINE, limit=20000)
    check("#6 new table tagged, same size", after.get("total") == out.get("drawn"), f"{after.get('total')} vs {out.get('drawn')}")
    replay = sewergems.band_refresh(refresh)
    after_replay = read("get_source_tags", quiet=True, source=src, source_id=LINE, limit=20000)
    check("#6 same-ID replay returns the existing edit without replacing table entities",
          replay.get("built") is True and replay.get("replayed") is True and after_replay == after)
    # a 0.24 import: the table has no tags -> found inside its frame
    edit("#6 clear the band table tags (as a 0.24 import)", [{"op": "source_tag_set", "clear": True,
                                                            "items": [{"handle": o["handle"]} for o in after.get("objects", [])]}])
    out = show("band_table_refresh (untagged)", sewergems.band_refresh({"line": LINE, "network": NET, "target": TARGET, "erase_untagged": True,
                                                                       "request_id": str(uuid.uuid4())}), 1500)
    check("#6 untagged old table found in its frame and erased", out.get("built") is True and out.get("oldTableFoundBy") == "window"
          and out.get("erased") == after.get("total"), f"{out.get('oldTableFoundBy')} {out.get('erased')} vs {after.get('total')}")


# ---------------------------------------------------------------- #19
def qa_19():
    lists = read("list_gravity_parts", quiet=True).get("partsLists", [])
    plist = max(lists, key=lambda l: l.get("partFamilies") or 0)
    key = plist.get("name") or plist["handle"]
    parts = read("list_gravity_parts", quiet=True, parts_list=key)
    pf = [f for f in parts.get("pipeFamilies", []) if f.get("sizes")]
    sf = [f for f in parts.get("structureFamilies", []) if f.get("sizes") and f.get("partType") == "StructJunction"]
    q = f"QA {tag}"
    edit("#19 fixture: a lone structure, a pipe with a free end, a line on layer 0", [
        {"op": "pipe_network_create", "name": q, "parts_list": key},
        {"op": "pipe_network_add", "network": q,
         "structures": [{"name": f"LONE {tag}", "at": [ox - 500, oy, 10], "family": sf[0]["family"], "size_index": 0},
                        {"name": f"END {tag}", "at": [ox - 400, oy, 10], "family": sf[0]["family"], "size_index": 0}],
         "pipes": [{"name": f"STUB {tag}", "start": [ox - 400, oy, 8], "end": [ox - 350, oy, 7.8], "family": pf[0]["family"],
                    "size_index": 0, "start_structure": f"END {tag}"}]},
        {"op": "draw_line", "start": [ox - 600, oy], "end": [ox - 590, oy], "layer": "0"}])
    out = show("qa_checks", qa.qa_checks({"target": TARGET}), 3000)
    f = out.get("findings", {})
    check("#19 all five checks report", set(f) == set(qa.QA_CHECKS), str(f))
    check("#19 lone structure found", any(s["name"] == f"LONE {tag}" for s in out["checks"]["lonely_structures"]["structures"]))
    check("#19 free pipe end found", any(p["name"] == f"STUB {tag}" and p["freeEnds"] == ["end"] for p in out["checks"]["open_pipe_ends"]["pipes"]))
    check("#19 layer 0 object counted", f.get("layer_0", 0) >= 1, str(f.get("layer_0")))
    check("#19 unused records listed (a new drawing has some)", isinstance(out["checks"]["unused"].get("byKind"), dict), str(out["checks"]["unused"]))


# ---------------------------------------------------------------- small API closures
def small():
    view = next(v for v in read("list_profile_views", quiet=True)["profileViews"] if v["name"] == f"{LINE} - Profile")
    (x0, y0, _), (x1, y1, _) = view["extents"]["min"], view["extents"]["max"]
    xy = [(x0 + x1) / 2, (y0 + y1) / 2]
    a = read("profile_view_point", profile_view=view["name"], points=[xy])
    pt = (a.get("fromPoints") or [{}])[0]
    check("small: profile_view_point XY -> station / elevation", pt.get("inside") is True, str(pt))
    if pt.get("inside"):
        b = read("profile_view_point", profile_view=view["name"], stations=[[pt["station"], pt["elevation"]]])
        back = (b.get("fromStations") or [{}])[0].get("at") or [0, 0]
        check("small: profile_view_point round trip within 0.01", abs(back[0] - xy[0]) < 0.01 and abs(back[1] - xy[1]) < 0.01, str(back))
    cs = read("alignment_cross_slope", alignment=LINE, stations=[0, 10])
    check("small: alignment_cross_slope answers per station (no superelevation: values or errors)", len(cs.get("rows", [])) == 2, str(cs)[:300])
    eg = f"TIN {tag}"
    grid = [[ox + i * 10, oy - 300 + j * 10, 5 + 0.1 * i] for i in range(8) for j in range(8)]
    edit("fixture: TIN for batch deletes", [{"op": "surface_create", "name": eg, "points": grid}])
    o = edit("small: surface_tin_edit deletes 2 lines (one given twice) and 2 vertices in one call", [{
        "op": "surface_tin_edit", "surface": eg,
        "delete_lines": [[ox + 15, oy - 300 + 30], [ox + 15, oy - 300 + 30.001], [ox + 45, oy - 300 + 50]],
        "delete_vertices": [[ox + 30, oy - 300 + 30], [ox + 60, oy - 300 + 60]]}], must=False)
    d = result(o).get("done") or {}
    check("small: batch deletes applied, duplicates removed", o.get("applied") is True and d.get("linesDeleted") == 2 and d.get("verticesDeleted") == 2,
          str(o.get("error") or d))


for fn in (compare_8, band_6, compare_8_erase, qa_19, small):
    try:
        fn()
    except Exception as exc:     # noqa: BLE001
        check(f"{fn.__name__} ran without a test-script error", False, f"{type(exc).__name__}: {exc}")

print()
fails = [k for k, v in RESULTS.items() if v != "PASS"]
print(f"{len(RESULTS) - len(fails)} / {len(RESULTS)} PASS")
print("ALL PASS" if not fails else "FAILED: " + "; ".join(fails))
sys.exit(1 if fails else 0)
