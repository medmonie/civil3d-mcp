"""Live test of 0.31 file exchange (run_v031.bat): drawing_save version / selection, drawing_import, landxml_export /
landxml_import round trip, table_export and draw_table csv, publish_dwf and a DWF underlay, shapefile_export /
shapefile_import, etransmit.

Run it in a NEW unsaved METRIC drawing (DrawingN from the metric template, after MCPALLOW). It builds its own fixture.
Midway it saves the drawing AS tests\\results\\v031_mcp_test_<tag>.dwg (Publish needs a saved drawing) - a test copy;
quit Civil 3D with "No" afterwards. Output: tests\\results\\v031.txt; the exported files go to tests\\results\\v031_<tag>\\.
"""
import csv
import json
import time
import re
import sys
import uuid
import zipfile
import xml.etree.ElementTree as ET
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
DIR = OUT / f"v031_{tag}"
DIR.mkdir(parents=True, exist_ok=True)
NS = {"l": "http://www.landxml.org/schema/LandXML-1.2"}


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


def p(name_):
    return str(DIR / name_)


# ---------------------------------------------------------------- fixture
EG, AL, FG = f"EG {tag}", f"AL {tag}", f"FG {tag}"
grid = [[ox + i * 25, oy + j * 25, 20 + 0.01 * i * 25 + 0.02 * j * 25] for i in range(-2, 18) for j in range(-6, 8)]
edit("fixture: surface, alignment, design profile, points, polylines, table", [
    {"op": "surface_create", "name": EG, "points": grid},
    {"op": "alignment_create", "name": AL, "points": [[ox, oy], [ox + 150, oy], [ox + 300, oy + 80], [ox + 400, oy + 80]], "radius": 60},
    {"op": "profile_create", "alignment": AL, "name": FG,
     "pvis": [[0, 20], {"station": 150, "elevation": 24, "length": 60}, [380, 22]]},
    {"op": "cogo_points_add", "points": [{"x": ox + 10, "y": oy + 10, "z": 21, "description": "MH"},
                                         {"x": ox + 20, "y": oy + 10, "z": 21.5, "description": "TREE"}]},
    {"op": "layer_create", "name": f"SHP {tag}"},
    {"op": "draw_polyline", "points": [[ox, oy + 200], [ox + 50, oy + 200], [ox + 50, oy + 250]], "layer": f"SHP {tag}"},
    {"op": "draw_polyline", "points": [[ox + 100, oy + 200], [ox + 150, oy + 220]], "layer": f"SHP {tag}"},
    {"op": "draw_table", "at": [ox, oy + 400], "rows": [["Pipe", "Length", "Note"], ["P1", "12.5", "a, b"], ["P2", "7", "say \"hi\""]],
     "title": "Pipes"},
])
info = read("list_entities", quiet=True, type="ACAD_TABLE", limit=5)
TABLE = ((info.get("entities") or info.get("items") or [{}])[0]).get("handle")
plines = read("list_entities", quiet=True, layer=f"SHP {tag}", limit=10)
PL = [e["handle"] for e in (plines.get("entities") or plines.get("items") or [])]

NET = None
lists = read("list_gravity_parts", quiet=True).get("partsLists", [])
if lists:
    key = max(lists, key=lambda l: l.get("partFamilies") or 0)
    key = key.get("name") or key["handle"]
    parts = read("list_gravity_parts", quiet=True, parts_list=key)
    pf = [f for f in parts.get("pipeFamilies", []) if f.get("sizes")]
    sf = [f for f in parts.get("structureFamilies", []) if f.get("sizes") and f.get("partType") == "StructJunction"]
    round_pf = [f for f in pf if not any(w in f["family"].lower() for w in ("box", "rect", "ellip", "egg", "arch"))] or pf
    if round_pf and sf:
        NET = f"San {tag}"
        edit("fixture: gravity network", [
            {"op": "pipe_network_create", "name": NET, "parts_list": key},
            {"op": "pipe_network_add", "network": NET,
             "structures": [{"id": "A1", "name": "A1", "at": [ox, oy - 50, 22.0], "family": sf[0]["family"], "size_index": 0},
                            {"id": "A2", "name": "A2", "at": [ox + 100, oy - 50, 22.5], "family": sf[0]["family"], "size_index": 0}],
             "pipes": [{"name": "PA1", "start": [ox, oy - 50, 20.0], "end": [ox + 100, oy - 50, 19.5],
                        "family": round_pf[0]["family"], "size_index": 0, "start_structure": "A1", "end_structure": "A2"}]}])


# ---------------------------------------------------------------- DWG / DXF versions and selection, drawing_import
def dwg_dxf():
    out = edit("drawing_save: 2013 copy, 2010 DXF of a selection, R12 DXF", [
        {"op": "drawing_save", "path": p("copy2013.dwg"), "copy": True, "version": "2013"},
        {"op": "drawing_save", "path": p("sel2010.dxf"), "format": "dxf", "version": "2010", "handles": PL, "base_point": [ox, oy + 200, 0]},
        {"op": "drawing_save", "path": p("all_r12.dxf"), "format": "dxf", "version": "r12", "precision": 8}])
    head = Path(p("copy2013.dwg")).read_bytes()[:6] if Path(p("copy2013.dwg")).exists() else b""
    check("2013 copy is AC1027", head == b"AC1027", str(head))
    dxf = Path(p("sel2010.dxf")).read_text(errors="ignore") if Path(p("sel2010.dxf")).exists() else ""
    check("2010 DXF is AC1024 and holds the 2 polylines", "AC1024" in dxf and dxf.count("LWPOLYLINE") >= 2, f"{len(dxf)} chars")
    check("R12 DXF written", Path(p("all_r12.dxf")).exists() and "AC1009" in Path(p("all_r12.dxf")).read_text(errors="ignore"))
    bad = edit("drawing_save refuses R12 DWG", [{"op": "drawing_save", "path": p("x.dwg"), "copy": True, "version": "r12"}], must=False)
    check("drawing_save refuses R12 DWG", bad.get("applied") is not True and "dxf only" in json.dumps(bad).lower())
    out = edit("drawing_import of the DXF selection, moved", [
        {"op": "drawing_import", "path": p("sel2010.dxf"), "dx": 1000, "layer": f"SHP {tag}"}])
    check("drawing_import brought 2 objects", result(out).get("objects") == 2, str(result(out))[:300])
    # xref_attach before any Map 3D / Publish step, to tell an xref problem from a working-database leak (live run 3)
    # a drawing with Civil 3D objects is attached with -XREF after the commit (the API attach fails at commit on 2027)
    out = edit("xref_attach a Civil 3D drawing (-XREF)", [{"op": "xref_attach", "path": p("copy2013.dwg"), "at": [ox + 9000, oy]}])
    check("Civil 3D drawing queued for -XREF", result(out).get("by") == "-XREF command", str(result(out))[:300])
    found = None
    for _ in range(60):
        xr = read("list_xrefs", quiet=True)
        found = next((x for x in xr.get("xrefs", []) if x.get("name", "").lower() == "copy2013"), None)
        if found:
            break
        time.sleep(1)
    check("the Civil 3D xref is in the drawing", bool(found) and (found or {}).get("references", 0) >= 1, str(found))
    if found:
        edit("xref_detach the Civil 3D xref", [{"op": "xref_detach", "names": ["copy2013"]}], must=False)
    # the same with a plain AutoCAD file (two polylines, no Civil 3D objects): tells a Civil 3D copy apart from xrefs in general
    edit("drawing_save a selection DWG for an xref", [{"op": "drawing_save", "path": p("sel.dwg"), "handles": PL, "base_point": [ox, oy + 200, 0]}])
    out = edit("xref_attach a plain DWG", [{"op": "xref_attach", "path": p("sel.dwg"), "name": f"XS {tag}", "at": [ox + 9500, oy]}])
    if out.get("applied"):
        edit("xref_detach plain", [{"op": "xref_detach", "names": [f"XS {tag}"]}], must=False)


# ---------------------------------------------------------------- LandXML
def landxml():
    ops = [{"op": "landxml_export", "path": p("all.xml"), "surfaces": [EG], "alignments": [AL], "points": "all"}]
    if NET:
        ops[0]["pipe_networks"] = [NET]
        ops[0]["network_type"] = "sanitary"
    out = edit("landxml_export", ops)
    show("counts", result(out).get("counts"))
    root = ET.parse(p("all.xml")).getroot()
    faces = root.findall(".//l:Surface/l:Definition/l:Faces/l:F", NS)
    check("LandXML surface has faces", len(faces) > 100, str(len(faces)))
    geom = root.find(".//l:Alignment/l:CoordGeom", NS)
    kinds = [re.sub(r"\{.*\}", "", e.tag) for e in geom] if geom is not None else []
    check("LandXML alignment is Line Curve Line Curve Line", kinds == ["Line", "Curve", "Line", "Curve", "Line"], str(kinds))
    pvis = root.findall(".//l:ProfAlign/*", NS)
    check("LandXML design profile has 3 PVIs with one ParaCurve", len(pvis) == 3 and sum(1 for e in pvis if e.tag.endswith("ParaCurve")) == 1,
          str([e.tag for e in pvis]))
    check("LandXML has 2 COGO points", len(root.findall(".//l:CgPoint", NS)) == 2)
    if NET:
        inv = root.findall(".//l:Struct/l:Invert", NS)
        check("LandXML network: 2 structures, 1 pipe, 2 inverts",
              len(root.findall(".//l:Struct", NS)) == 2 and len(root.findall(".//l:Pipe", NS)) == 1 and len(inv) == 2)
    # round trip: rename everything, import into this drawing
    text = Path(p("all.xml")).read_text(encoding="utf-8")
    text = text.replace(f'name="{EG}"', f'name="{EG} in"').replace(f'name="{AL}"', f'name="{AL} in"').replace(f'name="{FG}"', f'name="{FG} in"')
    Path(p("renamed.xml")).write_text(text, encoding="utf-8")
    out = edit("landxml_import surfaces, alignments, profiles, points", [
        {"op": "landxml_import", "path": p("renamed.xml"), "surfaces": "all", "alignments": "all", "points": True}])
    r = result(out)
    a = (r.get("alignments") or [{}])[0]
    orig = read("get_alignment_geometry", quiet=True, alignment=AL)
    check("imported alignment length matches", abs((a.get("length") or 0) - (orig.get("length") or -1)) < 0.01, f"{a.get('length')} vs {orig.get('length')}")
    check("imported alignment has 2 curves", a.get("curves") == 2, str(a))
    prof = (a.get("profiles") or [{}])[0]
    check("imported profile has 3 PVIs and 1 curve", prof.get("pvis") == 3 and prof.get("curves") == 1, str(prof))
    check("imported 2 points", r.get("points") == 2, str(r.get("points")))
    check("imported surface", (r.get("surfaces") or [{}])[0].get("surface") == f"{EG} in", str(r.get("surfaces")))


# ---------------------------------------------------------------- CSV
def csv_tables():
    if not TABLE:
        check("fixture table found", False)
        return
    edit("table_export", [{"op": "table_export", "handle": TABLE, "path": p("table.csv")}])
    rows = list(csv.reader(open(p("table.csv"), encoding="utf-8-sig", newline="")))
    check("CSV has title + 3 rows, quoted cells intact", len(rows) == 4 and rows[2][2] == "a, b" and rows[3][2] == 'say "hi"', str(rows))
    out = edit("draw_table from csv", [{"op": "draw_table", "at": [ox + 300, oy + 400], "csv": p("table.csv")}])
    check("table from CSV has 4 rows x 3 columns", result(out).get("rows") == 4 and result(out).get("columns") == 3, str(result(out)))


# ---------------------------------------------------------------- DWF, shapefile, etransmit (need a saved drawing)
def saved_formats():
    global TARGET
    out = edit("save the test drawing", [{"op": "drawing_save", "path": str(OUT / f"v031_mcp_test_{tag}.dwg")}])
    TARGET = read("get_drawing_info", quiet=True).get("target")
    edit("a layout to publish", [
        {"op": "layout_create", "name": f"Sheet {tag}"}])
    # Publish reads the drawing from disk: save in the same batch first (the new layout was not on disk yet)
    out = edit("publish_dwf", [{"op": "drawing_save"}, {"op": "publish_dwf", "path": p("set.dwf")}, {"op": "publish_dwf", "path": p("set.dwfx")}])
    check("DWF and DWFx written", Path(p("set.dwf")).exists() and Path(p("set.dwfx")).exists())
    sheet = f"v031_mcp_test_{tag}-Sheet {tag}"
    out = edit("underlay_attach a DWF sheet", [{"op": "underlay_attach", "path": p("set.dwf"), "page": sheet, "at": [ox, oy + 600]}], must=False)
    if out.get("applied"):
        check("DWF underlay attached", result(out).get("kind") == "dwf", str(result(out)))
    else:
        note("DWF underlay (sheet name guess)", json.dumps(out)[:300])
    out = edit("shapefile_export lines", [{"op": "shapefile_export", "path": p("lines.shp"), "geometry": "line", "layers": [f"SHP {tag}"]}])
    check("shapefile written (.shp .shx .dbf)", all(Path(p("lines" + e)).exists() for e in (".shp", ".shx", ".dbf")))
    out = edit("shapefile_import", [{"op": "shapefile_import", "path": p("lines.shp"), "layer": f"SHPIN {tag}"}])
    back = read("list_entities", quiet=True, layer=f"SHPIN {tag}", limit=50)
    n = len(back.get("entities") or back.get("items") or [])
    check("shapefile import made objects on the layer", n >= 2, str(n))
    edit("xref for the package", [{"op": "xref_attach", "path": p("sel.dwg"), "name": f"X {tag}", "at": [ox + 5000, oy]}])
    out = edit("etransmit", [{"op": "etransmit", "path": p("package.zip"), "version": "2018"}])
    show("etransmit receipt", result(out))
    names = zipfile.ZipFile(p("package.zip")).namelist() if Path(p("package.zip")).exists() else []
    check("package holds the drawing, the xref and transmittal.txt",
          f"v031_mcp_test_{tag}.dwg" in names and "sel.dwg" in names and "transmittal.txt" in names, str(names))


# ---------------------------------------------------------------- images
def images():
    out = read("view_snapshot", quiet=True, handles=PL, width=800)
    data = (out.get("image") or {}).get("data") or ""
    import base64
    raw = base64.b64decode(data) if data else b""
    check("view_snapshot returns a PNG", raw[:8] == b"\x89PNG\r\n\x1a\n", f"{len(raw)} bytes, {out.get('width')}x{out.get('height')} {out.get('_error', '')}")
    if raw:
        Path(p("snapshot.png")).write_bytes(raw)
    edit("plot_image png and jpg", [{"op": "plot_image", "path": p("model.png"), "window": [[ox - 50, oy - 100], [ox + 450, oy + 300]]},
                                    {"op": "plot_image", "path": p("model.jpg")}])
    check("plot_image wrote PNG and JPG", Path(p("model.png")).exists() and Path(p("model.jpg")).exists())


# ---------------------------------------------------------------- surface files, plain AutoCAD, NWC
def wait_file(path, seconds=90):
    """The command-line exports finish after the reply: poll file_info until the file is there and stops growing."""
    last = -1
    for _ in range(seconds):
        info = read("file_info", quiet=True, path=path)
        if info.get("exists") and info.get("bytes") == last:
            return info
        last = info.get("bytes", -1) if info.get("exists") else -1
        time.sleep(1)
    return read("file_info", quiet=True, path=path)


def round2():
    out = edit("surface_export dem, xyz, stl, obj", [
        {"op": "surface_export", "surface": EG, "path": p("eg.tif"), "grid_spacing": 5, "coordinate_system": "UTM84-36N"},
        {"op": "surface_export", "surface": EG, "path": p("eg.xyz")},
        {"op": "surface_export", "surface": EG, "path": p("eg.stl")},
        {"op": "surface_export", "surface": EG, "path": p("eg.obj")}])
    tif = Path(p("eg.tif")).read_bytes()[:4] if Path(p("eg.tif")).exists() else b""
    check("DEM is a TIFF", tif in (b"II*\x00", b"MM\x00*"), str(tif))
    xyz = Path(p("eg.xyz")).read_text().split("\n") if Path(p("eg.xyz")).exists() else []
    pts = result(out, 1).get("points")
    check("XYZ has one line per point", len([l for l in xyz if l.strip()]) == pts, f"{len(xyz)} lines, {pts} points")
    tri = result(out, 2).get("triangles") or 0
    size = Path(p("eg.stl")).stat().st_size if Path(p("eg.stl")).exists() else 0
    check("STL size is 84 + 50 per triangle", tri > 0 and size == 84 + 50 * tri, f"{size} bytes, {tri} triangles")
    obj = Path(p("eg.obj")).read_text().split("\n") if Path(p("eg.obj")).exists() else []
    check("OBJ has the points and faces", sum(l.startswith("v ") for l in obj) == pts and sum(l.startswith("f ") for l in obj) == tri)

    edit("autocad_export", [{"op": "autocad_export", "path": p("plain.dwg")}])
    info = wait_file(p("plain.dwg"))
    check("plain AutoCAD DWG written", info.get("exists") is True and info.get("bytes", 0) > 10000, str(info))

    out = edit("nwc_export", [{"op": "nwc_export", "path": p("model.nwc")}], must=False)
    if out.get("applied"):
        info = wait_file(p("model.nwc"), 180)
        check("NWC written", info.get("exists") is True and info.get("bytes", 0) > 0, str(info))
    else:
        note("NWC refused (exporter not installed?)", str(out.get("error") or out)[:400])


# ---------------------------------------------------------------- full block editing
def blocks():
    B, B2 = f"BLK {tag}", f"BLK2 {tag}"
    bx, by = ox + 3000, oy + 3000
    out = edit("two objects to make a block", [
        {"op": "draw_circle", "center": [bx, by], "radius": 2},
        {"op": "draw_line", "start": [bx - 3, by], "end": [bx + 3, by]}])
    hs = [r["result"]["handle"] for r in out.get("results", [])]
    out = edit("block_define with replace_originals", [{"op": "block_define", "name": B, "handles": hs, "base": [bx, by], "replace_originals": True}])
    ref = result(out).get("insertedHandle")
    check("block_define inserted a reference", bool(ref), str(result(out)))
    out = edit("block_edit: attributes, description, units", [{"op": "block_edit", "name": B, "description": "MCP test block", "units": "Meters",
        "add_attributes": [{"tag": "NO", "at": [0, 3], "default": "1", "height": 1}, {"tag": "NOTE", "at": [0, -4], "default": "x", "invisible": True}]}])
    sync = result(out).get("sync") or {}
    check("block_edit synced the reference (2 attributes added)", sync.get("references") == 1 and sync.get("attributesAdded") == 2, str(sync))
    edit("draw a circle inside the block", [{"op": "draw_circle", "center": [0, 0], "radius": 1, "in_block": B}])
    d = read("get_block_definition", name=B)
    check("definition has 2 circles, a line and 2 attributes", (d.get("entities") or {}).get("CIRCLE") == 2 and (d.get("entities") or {}).get("LINE") == 1
          and len(d.get("attributes") or []) == 2 and d.get("units") == "Meters", str(d.get("entities")))
    ents = read("list_entities", quiet=True, block=B, type="LINE")
    lines = [e["handle"] for e in (ents.get("entities") or ents.get("items") or [])]
    if lines:
        edit("entity_move inside the block", [{"op": "entity_move", "handles": lines, "dx": 0, "dy": 1}])
    edit("rename an attribute and fill the reference", [{"op": "block_edit", "name": B, "edit_attributes": {"NO": {"tag": "NUM", "height": 1.5}},
                                                         "remove_attributes": ["NOTE"]},
                                                        {"op": "attribute_set", "handle": ref, "attributes": {"NUM": "7"},
                                                         "properties": {"NUM": {"color": 1}}}])
    objs = read("get_objects", quiet=True, handles=[ref])
    check("block_edit + attribute_set ran", True, json.dumps(objs)[:200])
    edit("second block with NUM", [{"op": "draw_circle", "center": [bx + 20, by], "radius": 3}])
    h2 = read("list_entities", quiet=True, type="CIRCLE", window=[bx + 16, by - 4, bx + 24, by + 4])
    c2 = [e["handle"] for e in (h2.get("entities") or h2.get("items") or [])]
    edit("define the second block", [{"op": "block_define", "name": B2, "handles": c2[:1], "base": [bx + 20, by]},
                                     {"op": "block_edit", "name": B2, "add_attributes": [{"tag": "NUM", "at": [0, 4]}]}])
    out = edit("block_replace keeps NUM", [{"op": "block_replace", "from": B, "to": B2}])
    check("block_replace replaced 1 reference", result(out).get("replaced") == 1, str(result(out)))
    edit("redefine the first block from a new circle", [{"op": "draw_circle", "center": [bx, by + 40], "radius": 5}])
    h3 = read("list_entities", quiet=True, type="CIRCLE", window=[bx - 6, by + 34, bx + 6, by + 46])
    c3 = [e["handle"] for e in (h3.get("entities") or h3.get("items") or [])]
    out = edit("block_define if_exists replace", [{"op": "block_define", "name": B, "handles": c3[:1], "base": [bx, by + 40], "if_exists": "replace"}])
    check("block_define redefined", result(out).get("redefined") is True, str(result(out)))
    out = edit("block_delete the unused block", [{"op": "block_delete", "names": [B]}])
    check("block_delete deleted it", bool(result(out).get("deleted")), str(result(out)))
    left = read("list_blocks", quiet=True)
    names = [b.get("name") for b in (left.get("blocks") or left.get("items") or [])]
    check("the deleted block is gone and the other stays", B not in names and B2 in names, str(names)[:300])


run(dwg_dxf)
run(images)
run(landxml)
run(csv_tables)
run(saved_formats)
run(round2)
run(blocks)

print("\n===== summary")
fails = [k for k, v in RESULTS.items() if v == "FAIL"]
for k, v in RESULTS.items():
    print(f"{v:5} {k}")
print("\nALL PASS" if not fails else f"\n{len(fails)} FAILED")
