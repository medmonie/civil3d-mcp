"""Live test of 0.26 (run_v026.bat): section and profile label pack, other labels, sheet index (#37), fit-to-paper
PDF (#47), and the Phase 1 debt: crossing pressure labels with a built crossing fixture.

Run it in a NEW unsaved METRIC drawing (DrawingN from the metric template, after MCPALLOW). It builds its own fixture:
surface, two alignments, a design profile with a crest and a sag, gravity and pressure networks along and across the
alignment, sample lines with section views, a catchment, three layouts (two with the title block from
..\\Drawing with title block attribute\\, read without opening it, and one A0 sheet). Nothing is saved.
Output: tests\\results\\v026.txt; the two PDFs go to tests\\results\\.
"""
import json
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
ACADVER = str((call("ping", {}) or {}).get("acadVersion") or "")
try:
    IS_2027 = float(re.match(r"[\d.]+", ACADVER).group(0)) >= 26.0    # AutoCAD R26 = Civil 3D 2027
except (AttributeError, ValueError):
    IS_2027 = True
tag = uuid.uuid4().hex[:4]
ox, oy = 50000.0, 50000.0
OUT = Path(__file__).resolve().parent / "results"
TB_FOLDER = Path(__file__).resolve().parents[2] / "Drawing with title block attribute"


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


def result(out, i=0):
    try:
        return out["results"][i]["result"]
    except (KeyError, IndexError, TypeError):
        return {}


def warnings(out):
    return out.get("warnings") or []


def run(fn):
    try:
        fn()
    except Exception as exc:     # noqa: BLE001
        check(f"{fn.__name__} ran without a test-script error", False, f"{type(exc).__name__}: {exc}")


# ---------------------------------------------------------------- fixture
EG, AL, AL2, PROF = f"EG {tag}", f"AL {tag}", f"AL2 {tag}", f"FG {tag}"
GN, XN, PN, XP = f"G {tag}", f"X {tag}", f"P {tag}", f"XP {tag}"
GRP, PV = f"SLG {tag}", f"PV {tag}"
grid = [[ox + i * 20, oy + j * 20, 10 + 0.02 * i * 20 + 0.01 * j * 20] for i in range(-2, 14) for j in range(-5, 6)]
edit("fixture: surface, alignments, design profile with crest and sag, profile view", [
    {"op": "surface_create", "name": EG, "points": grid},
    {"op": "alignment_create", "name": AL, "points": [[ox, oy], [ox + 200, oy]]},
    {"op": "alignment_create", "name": AL2, "points": [[ox, oy + 150], [ox + 80, oy + 150], [ox + 160, oy + 200], [ox + 240, oy + 200]],
     "curves": [None, 60]},
    {"op": "profile_from_surface", "alignment": AL, "surface": EG, "name": f"EG {tag} P"},
    {"op": "profile_create", "alignment": AL, "name": PROF,
     "pvis": [[0, 10.5], {"station": 60, "elevation": 13.5, "length": 30}, {"station": 130, "elevation": 11.0, "length": 30}, [200, 14.5]]},
    {"op": "profile_view_create", "alignment": AL, "at": [ox, oy - 300], "name": PV}])

lists = read("list_gravity_parts", quiet=True).get("partsLists", [])
plist = max(lists, key=lambda l: l.get("partFamilies") or 0) if lists else {}
gkey = plist.get("name") or plist.get("handle")
parts = read("list_gravity_parts", quiet=True, parts_list=gkey) if gkey else {}
pf = [f for f in parts.get("pipeFamilies", []) if f.get("sizes") and not any(w in f["family"].lower() for w in ("box", "rect", "ellip", "egg", "arch"))]
sf = [f for f in parts.get("structureFamilies", []) if f.get("sizes") and f.get("partType") == "StructJunction"]
HAVE_GRAVITY = bool(pf and sf)
check("fixture: gravity pipe and structure families", HAVE_GRAVITY, str(gkey))
if HAVE_GRAVITY:
    P, S = pf[0]["family"], sf[0]["family"]
    def mh(n, x, y, z):
        return {"id": n, "name": f"{n}-{tag}", "at": [x, y, z], "family": S, "size_index": 0}
    def pipe(n, a, b, s, e):
        return {"name": f"{n}-{tag}", "start": a, "end": b, "family": P, "size_index": 0, "start_structure": f"{s}-{tag}", "end_structure": f"{e}-{tag}"}
    edit("fixture: gravity network along the alignment (manhole at station 100) and one crossing it at 120", [
        {"op": "pipe_network_create", "name": GN, "parts_list": gkey, "reference_surface": EG, "reference_alignment": AL},
        {"op": "pipe_network_add", "network": GN,
         "structures": [mh("M1", ox + 20, oy + 5, 10.9), mh("M2", ox + 100, oy + 5, 12.5), mh("M3", ox + 180, oy + 5, 14.1)],
         "pipes": [pipe("G1", [ox + 20, oy + 5, 8.0], [ox + 100, oy + 5, 8.8], "M1", "M2"),
                   pipe("G2", [ox + 100, oy + 5, 8.8], [ox + 180, oy + 5, 9.6], "M2", "M3")]},
        {"op": "pipe_network_create", "name": XN, "parts_list": gkey, "reference_surface": EG},
        {"op": "pipe_network_add", "network": XN,
         "structures": [mh("X1", ox + 120, oy - 40, 11.9), mh("X2", ox + 120, oy + 40, 12.7)],
         "pipes": [pipe("XG1", [ox + 120, oy - 40, 9.0], [ox + 120, oy + 40, 9.4], "X1", "X2")]}])

plists = [l for l in (read("list_pressure_part_sizes", quiet=True).get("partsLists") or []) if isinstance(l.get("pipeSizes"), int) and l["pipeSizes"] > 0]
pkey = (lambda b: (b.get("name") or b["handle"]) if b else None)(max(plists, key=lambda l: l["pipeSizes"]) if plists else None)
check("fixture: a pressure parts list", bool(pkey), str(pkey))
HAVE_PRESSURE = False
if pkey:
    o = edit("fixture: pressure network along the alignment (elbow at station 150) and one crossing it at 70", [
        {"op": "pressure_network_create", "name": PN, "parts_list": pkey, "reference_surface": EG},
        {"op": "pressure_add", "network": PN,
         "pipes": [{"id": "PA", "start": [ox + 20, oy - 5, 9.0], "end": [ox + 150, oy - 5, 9.0], "size": 150, "match": "ductile"},
                   {"id": "PB", "start": [ox + 150, oy - 5, 9.0], "end": [ox + 150, oy - 30, 9.0], "size": 150, "match": "ductile"}],
         "fittings": [{"id": "E1", "at": [ox + 150, oy - 5, 9.0], "type": "Elbow", "size": 150, "match": "90 degree"}]},
        {"op": "pressure_network_create", "name": XP, "parts_list": pkey, "reference_surface": EG},
        {"op": "pressure_add", "network": XP,
         "pipes": [{"start": [ox + 70, oy - 40, 9.5], "end": [ox + 70, oy + 40, 9.5], "size": 150, "match": "ductile"}]}])
    HAVE_PRESSURE = o.get("applied") is True

edit("fixture: sample lines at 50 / 100 / 150, sources sampled, section views", [
    {"op": "sample_lines_create", "alignment": AL, "group": GRP, "stations": [50, 100, 150], "left_width": 40, "right_width": 40,
     "prefix": f"SL{tag}-"},
    {"op": "sample_sources_set", "alignment": AL, "group": GRP},
    {"op": "section_views_create", "alignment": AL, "group": GRP, "at": [ox, oy - 700]}])
if HAVE_GRAVITY:
    edit("fixture: gravity network in the section views", [{"op": "parts_to_section_views", "network": GN, "alignment": AL, "group": GRP}])
VIEWS = [v for v in read("list_section_views", quiet=True).get("sectionViews", []) if v.get("group") == GRP]
check("fixture: three section views", len(VIEWS) == 3, str([v.get("name") for v in VIEWS]))


# ---------------------------------------------------------------- section labels
def section_labels():
    if HAVE_GRAVITY:
        o = edit("section_labels_add gravity parts", [{"op": "section_labels_add", "alignment": AL, "group": GRP, "network": GN}], must=False)
        r = result(o).get("parts") or {}
        check("section: gravity pipe labels in the views", o.get("applied") is True and r.get("pipeLabels", 0) >= 2, str(o.get("error") or r)[:300])
        check("section: manhole M2 (station 100) labelled", r.get("structureLabels", 0) >= 1, str(r)[:200])
        check("section: default pipe style is not a 'no labels' style", not re.search(r"(^|[^a-z])no\s*label", str(r.get("pipeStyle")), re.I),
              str(r.get("pipeStyle")))
        o = edit("section_labels_add without parts shown is refused", [
            {"op": "section_labels_add", "alignment": AL, "group": GRP, "network": XN}], must=False)
        check("section: a network not shown in the views is refused", o.get("applied") is False, str(o.get("error"))[:200])
    if HAVE_PRESSURE:
        o = edit("section_labels_add pressure parts", [{"op": "section_labels_add", "alignment": AL, "group": GRP, "network": PN}], must=False)
        r = result(o).get("parts") or {}
        check("section: pressure pipe labels where PA crosses the lines", o.get("applied") is True and r.get("pipeLabels", 0) >= 2,
              str(o.get("error") or r)[:300])
        check("section: elbow at station 150 labelled", r.get("fittingLabels", 0) >= 1, str(r)[:200])
    o = edit("section_labels_add surface label groups + sample line labels", [
        {"op": "section_labels_add", "alignment": AL, "group": GRP, "source": EG, "major_offset": 10, "minor_offset": 5,
         "grade_breaks": True, "segments": True, "sample_lines": True}], must=False)
    r = result(o)
    g = r.get("groups") or {}
    check("section: offset, minor offset, grade break, segment groups in every view",
          o.get("applied") is True and g.get("labelGroups", 0) >= 4 * len(VIEWS), str(o.get("error") or g)[:300])
    check("section: sample line labels", bool((r.get("sampleLineLabels") or {}).get("handle")), str(r.get("sampleLineLabels")))
    o = edit("section_labels_add minor without major refused", [
        {"op": "section_labels_add", "alignment": AL, "group": GRP, "source": EG, "minor_offset": 5}], must=False)
    check("section: minor_offset without major_offset refused", o.get("applied") is False, str(o.get("error"))[:200])
    if VIEWS:
        v = VIEWS[1]
        o = edit("section_view_label_add offset-elevation", [
            {"op": "section_view_label_add", "section_view": v["name"], "offset": 5, "elevation": 12}], must=False)
        check("section view: offset-elevation label", o.get("applied") is True and bool(result(o).get("handle")), str(o.get("error"))[:200])
        ext = ((read("get_objects", quiet=True, handles=[v["handle"]]).get("objects") or [{}])[0].get("extents")) or {}
        if ext:
            (x0, y0, _), (x1, y1, _) = ext["min"], ext["max"]
            cx = (x0 + x1) / 2
            o = edit("section_view_label_add depth", [
                {"op": "section_view_label_add", "section_view": v["handle"], "type": "depth",
                 "from": [cx, y0 + 0.6 * (y1 - y0)], "to": [cx, y0 + 0.3 * (y1 - y0)]}], must=False)
            check("section view: depth label", o.get("applied") is True, str(o.get("error"))[:200])
        else:
            check("section view: extents read for the depth label", False)


# ---------------------------------------------------------------- profile labels, crossing labels
def profile_labels():
    o = edit("profile_labels_add every group", [
        {"op": "profile_labels_add", "profile_view": PV, "profile": PROF, "major_interval": 50, "minor_interval": 10,
         "geometry_points": True, "grade_breaks": True, "curves": True, "lines": True}], must=False)
    groups = [g["kind"] for g in result(o).get("labelGroups", [])]
    check("profile: station, geometry point, grade break, crest, sag, line groups",
          o.get("applied") is True and len(groups) >= 7, f"{groups} {warnings(o)}"[:300])
    o = edit("profile_labels_add with nothing asked is refused", [{"op": "profile_labels_add", "profile_view": PV, "profile": PROF}], must=False)
    check("profile: empty request refused", o.get("applied") is False, str(o.get("error"))[:150])
    if HAVE_GRAVITY:
        edit("fixture: crossing gravity network shown in the profile view", [
            {"op": "profile_view_add_parts", "profile_view": PV, "pipe_network": XN}])
        o = edit("crossing_pipe_labels_add", [{"op": "crossing_pipe_labels_add", "profile_view": PV, "network": XN}], must=False)
        if IS_2027:
            check(f"profile: crossing gravity pipe labelled (2027, ACADVER {ACADVER})", o.get("applied") is True and result(o).get("labels", 0) >= 1,
                  str(o.get("error") or result(o))[:300])
        else:
            check("profile: crossing_pipe_labels_add refused before 2027", o.get("applied") is False and "2027" in str(o.get("error")),
                  str(o.get("error"))[:200])
    if HAVE_PRESSURE:
        edit("fixture: crossing pressure network shown in the profile view", [
            {"op": "profile_view_add_parts", "profile_view": PV, "pressure_network": XP}])
        o = edit("crossing_pressure_labels_add (0.25 debt)", [
            {"op": "crossing_pressure_labels_add", "profile_view": PV, "pressure_network": XP}], must=False)
        check("debt: crossing pressure pipe labelled", o.get("applied") is True and result(o).get("labels", 0) >= 1,
              str(o.get("error") or result(o))[:300])


# ---------------------------------------------------------------- alignment, catchment, segment labels
def other_labels():
    o = edit("alignment_labels_add PIs + design speeds + station equations + superelevation", [
        {"op": "alignment_labels_add", "alignment": AL2, "pis": True, "design_speeds": True, "station_equations": True,
         "superelevation": True}], must=False)
    groups = {g["kind"]: g for g in result(o).get("labelGroups", [])}
    pis = groups.get("PIs") or {}
    check("alignment: PI labels on the tangent-tangent PI and the curve", o.get("applied") is True and pis.get("labels", 0) >= 2,
          str(o.get("error") or pis)[:300])
    check("alignment: PI labels without a refused-style retry", not any("refused" in w for w in warnings(o)), str(warnings(o))[:300])
    note("alignment: other groups made", f"{sorted(groups)} warnings {warnings(o)}"[:300])
    o = edit("fixture: catchment on the surface", [
        {"op": "catchment_create", "name": f"C1-{tag}", "surface": EG,
         "boundary": [[ox + 40, oy + 20, 0], [ox + 120, oy + 20, 0], [ox + 120, oy + 80, 0], [ox + 40, oy + 80, 0]],
         "flow_from": [ox + 115, oy + 75]}], must=False)
    if o.get("applied"):
        o = edit("catchment_labels_add area + flow segments", [
            {"op": "catchment_labels_add", "names": [f"C1-{tag}"], "flow_segments": True}], must=False)
        r = result(o)
        check("catchment: area label", o.get("applied") is True and r.get("areaLabels") == 1, str(o.get("error") or r)[:300])
        check("catchment: flow segment labels", r.get("flowSegmentLabels", 0) >= 1, str(r)[:200])
    else:
        check("fixture: catchment created", False, str(o.get("error"))[:200])
    o = edit("fixture: a line and a polyline", [
        {"op": "draw_line", "start": [ox, oy + 300, 0], "end": [ox + 50, oy + 300, 0]},
        {"op": "draw_polyline", "points": [[ox, oy + 320], [ox + 30, oy + 340], [ox + 60, oy + 320]]}])
    hs = [result(o, 0).get("handle"), result(o, 1).get("handle")]
    o = edit("segment_labels_add on a line and a polyline", [{"op": "segment_labels_add", "handles": hs}], must=False)
    check("segment: general segment labels", o.get("applied") is True and result(o).get("generalSegmentLabels") == 2,
          str(o.get("error") or result(o))[:300])
    o = edit("segment_labels_add all_parcel_segments in a drawing without parcels", [
        {"op": "segment_labels_add", "all_parcel_segments": True}], must=False)
    check("segment: no parcel segments is refused", o.get("applied") is False and "parcel" in str(o.get("error")), str(o.get("error"))[:200])


# ---------------------------------------------------------------- sheet index (#37)
def sheet_index():
    files = sorted(TB_FOLDER.glob("*.dwg"))
    if not files:
        check("fixture: title block drawing found", False, str(TB_FOLDER))
        return
    src = str(files[0])
    info = read("inspect_file", quiet=True, path=src, limit=2000)
    blocks = [b for b in info.get("blocks", []) if b.get("attributes")]
    if not blocks:
        check("fixture: attributed title block in the source drawing", False, str(info.get("error") or "")[:200])
        return
    blk = max(blocks, key=lambda b: (b.get("references") or 0, len(b["attributes"])))
    tags = [a["tag"] for a in blk["attributes"]]
    show("title block tags", {"block": blk["name"], "tags": tags})

    def find(pattern):
        return next((t for t in tags if re.search(pattern, t, re.I)), None)
    num_t = find(r"(SHEET|DWG|DRAWING|DRG).*NO|^NO$|NUMBER") or tags[0]
    title_t = find(r"TITLE") or (tags[1] if len(tags) > 1 else tags[0])
    rev_t = find(r"^REV") or (tags[2] if len(tags) > 2 else tags[-1])
    lays = [f"S1 {tag}", f"S2 {tag}"]
    ops = [{"op": "layout_create", "name": n} for n in lays]
    for i, n in enumerate(lays):
        ops.append({"op": "title_block_insert", "layout": n, "path": src, "block": blk["name"], "replace": i == 0,
                    "attributes": {num_t: f"C-{tag}-0{i + 1}", title_t: f"SHEET TITLE {i + 1}", rev_t: f"R{i}"}})
    edit("fixture: two layouts with the title block filled", ops)
    o = edit("sheet_index_table (read only)", [
        {"op": "sheet_index_table", "layouts": lays, "title_block": blk["name"], "number_tag": num_t, "title_tag": title_t,
         "revision_tag": rev_t}], must=False)
    rows = {s["layout"]: s for s in result(o).get("sheets", [])}
    ok = all(rows.get(n, {}).get("sheetNo") == f"C-{tag}-0{i + 1}" and rows[n].get("revision") == f"R{i}" for i, n in enumerate(lays))
    check("#37 sheet number, title and revision read from each layout's title block", o.get("applied") is True and ok, str(rows)[:400])
    o = edit("sheet_index_table drawn in model space (default tags)", [
        {"op": "sheet_index_table", "layouts": lays, "at": [ox, oy + 500, 0]}], must=False)
    r = result(o)
    check("#37 table drawn with a row per layout (+ title + header)", o.get("applied") is True and (r.get("table") or {}).get("rows") == len(lays) + 2,
          str(o.get("error") or r)[:300])
    note("#37 tags the defaults found", str(r.get("tagsUsed")))


# ---------------------------------------------------------------- fit to paper (#47)
def pdf_size(path):
    data = Path(path).read_bytes()
    m = re.search(rb"/MediaBox\s*\[\s*([\d.\-]+)\s+([\d.\-]+)\s+([\d.\-]+)\s+([\d.\-]+)", data)
    if not m:
        return None
    w, h = float(m.group(3)) - float(m.group(1)), float(m.group(4)) - float(m.group(2))
    return round(w * 25.4 / 72), round(h * 25.4 / 72)


def fit_47():
    lay = f"A0 {tag}"
    o = edit("fixture: A0 layout (DWG To PDF, ISO full bleed A0, 1:1) with an 1189 x 841 border", [
        {"op": "layout_create", "name": lay},
        {"op": "page_setup_set", "layout": lay, "device": "DWG To PDF.pc3", "paper": "ISO full bleed A0", "scale": "1:1"},
        {"op": "draw_polyline", "points": [[0, 0], [1189, 0], [1189, 841], [0, 841]], "closed": True, "layout": lay},
        {"op": "draw_text", "text": f"A0 SHEET {tag}", "at": [1100, 20, 0], "height": 10, "layout": lay}])
    if not o.get("applied"):
        return
    o = edit("#47 page_setup_set paper A1 + scale fit", [
        {"op": "page_setup_set", "layout": lay, "paper": "ISO full bleed A1", "scale": "fit"}], must=False)
    r = result(o)
    check("#47 page setup reads back fit, extents, centred", r.get("scale") == "fit" and r.get("plotArea") == "Extents" and r.get("centered") is True,
          str(o.get("error") or r)[:300])
    OUT.mkdir(exist_ok=True)
    pdf = OUT / f"v026_fit_{tag}.pdf"
    o = edit("#47 plot_pdf the A0 layout set to fit A1", [{"op": "plot_pdf", "path": str(pdf), "layout": lay, "overwrite": True}], must=False)
    size = pdf_size(pdf) if pdf.exists() else None
    check("#47 PDF written on A1 paper (841 x 594)", size is not None and sorted(size) == [594, 841], f"{size} {o.get('error') or ''}")
    note("#47 LOOK at the PDF: the whole A0 border must be on the page", str(pdf))
    lay2 = f"A0b {tag}"
    edit("fixture: a second A0 layout at 1:1", [
        {"op": "layout_create", "name": lay2},
        {"op": "page_setup_set", "layout": lay2, "device": "DWG To PDF.pc3", "paper": "ISO full bleed A0", "scale": "1:1"},
        {"op": "draw_polyline", "points": [[0, 0], [1189, 0], [1189, 841], [0, 841]], "closed": True, "layout": lay2}])
    pdf2 = OUT / f"v026_unscaled_{tag}.pdf"
    o = edit("#47 plot_pdf paper A1 on a 1:1 A0 layout warns", [
        {"op": "plot_pdf", "path": str(pdf2), "layout": lay2, "paper": "A1", "overwrite": True}], must=False)
    check("#47 warning: laid out on A0 at its own scale", any("not scaled" in w for w in warnings(o)), str(warnings(o))[:300])


for fn in (section_labels, profile_labels, other_labels, sheet_index, fit_47):
    run(fn)

print()
fails = [k for k, v in RESULTS.items() if v == "FAIL"]
passed = sum(1 for v in RESULTS.values() if v == "PASS")
print(f"{passed} / {passed + len(fails)} PASS ({sum(1 for v in RESULTS.values() if v == 'INFO')} INFO)")
print("ALL PASS" if not fails else "FAILED: " + "; ".join(fails))
