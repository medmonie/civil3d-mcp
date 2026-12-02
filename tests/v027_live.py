"""Live test of 0.27 (run_v027.bat): AutoCAD and style packages A-F of claude/AUTOCAD_STYLE_GAP_0.26.md.

A text_set (rotation, justification, position, style, width factor, oblique, MTEXT mask / width / spacing), label_set,
  alignment_geometry_edit; B style_set, style_display_set, label_style_edit, style_transfer, get_style settable /
  display; C offset, explode, join, mirror, break, extend, polyline_edit, arrays; D entity_set lineweight /
  transparency / linetype scale, draw_order, layer_viewport_set, hatch_set, table_set; E publish_pdf (A1 + A3 in one
  PDF); F dimensions (rotated, radial, diametric, angular, angular_lines, arc_length, ordinate), xline / ray, mline,
  solid, xref overlay + xref_clip.

Run it in a NEW unsaved METRIC drawing (DrawingN from the metric template, after MCPALLOW). It builds its own fixture.
At the end it saves the drawing AS tests\\results\\v027_mcp_test_<tag>.dwg (publish_pdf needs a saved drawing) - a test
copy; quit Civil 3D with "No" afterwards. Output: tests\\results\\v027.txt; the PDF and the style file go to tests\\results\\.
"""
import json
import math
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
ox, oy = 60000.0, 60000.0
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


def result(out, i=0):
    try:
        return out["results"][i]["result"]
    except (KeyError, IndexError, TypeError):
        return {}


def refused(out, needle=""):
    text = json.dumps(out, default=str)
    return out.get("applied") is not True and needle.lower() in text.lower()


def warnings(out):
    return out.get("warnings") or []


def run(fn):
    try:
        fn()
    except Exception as exc:     # noqa: BLE001
        check(f"{fn.__name__} ran without a test-script error", False, f"{type(exc).__name__}: {exc}")


def near(a, b, tol=1e-3):
    return a is not None and b is not None and abs(float(a) - float(b)) <= tol


def ents(type_, window, limit=200):
    out = read("list_entities", quiet=True, type=type_, window=window, limit=limit)
    return out.get("entities") or out.get("items") or []


# ---------------------------------------------------------------- fixture
EG, AL, PV = f"EG {tag}", f"AL {tag}", f"PV {tag}"
grid = [[ox + i * 25, oy + j * 25, 20 + 0.01 * i * 25 + 0.02 * j * 25] for i in range(-2, 18) for j in range(-6, 8)]
edit("fixture: surface, alignment, surface profile, profile view", [
    {"op": "surface_create", "name": EG, "points": grid},
    {"op": "alignment_create", "name": AL, "points": [[ox, oy], [ox + 150, oy], [ox + 300, oy + 80], [ox + 400, oy + 80]], "radius": 60},
    {"op": "profile_from_surface", "alignment": AL, "surface": EG, "name": f"EG {tag} P"},
    {"op": "profile_view_create", "alignment": AL, "at": [ox, oy - 400], "name": PV}])


# ---------------------------------------------------------------- A: text_set
def text_pack():
    x, y = ox, oy + 500
    o = edit("fixture: TEXT and MTEXT", [
        {"op": "draw_text", "text": f"T {tag}", "at": [x, y, 0], "height": 2.5},
        {"op": "draw_mtext", "text": f"M {tag} line one line two", "at": [x, y + 20, 0], "height": 2.5}])
    th, mh = result(o, 0).get("handle"), result(o, 1).get("handle")
    o = edit("text_set TEXT: rotation 30, MiddleCenter at a point, width factor 0.8, oblique 15", [
        {"op": "text_set", "handle": th, "rotation_deg": 30, "justify": "MiddleCenter", "at": [x + 5, y + 5],
         "width_factor": 0.8, "oblique_deg": 15, "height": 3.5}])
    r = (result(o).get("objects") or [{}])[0]
    check("text_set TEXT reports rotation 30 and the new anchor", near(r.get("rotationDeg"), 30) and r.get("at", [0])[0] == x + 5, str(r))
    t = [e for e in ents("TEXT", [x - 50, y - 50, x + 50, y + 50]) if f"T {tag}" in json.dumps(e)]
    check("list_entities sees the TEXT rotated 30 deg", bool(t) and near((t[0].get("geometry") or {}).get("rotationDeg"), 30, 0.01), str(t[:1])[:300])
    o = edit("text_set MTEXT: rotation, width, line spacing, background mask", [
        {"op": "text_set", "handle": mh, "rotation_deg": 90, "width": 40, "line_spacing": 1.5, "background_mask": True,
         "mask_scale": 1.2, "mask_color": "background", "justify": "MiddleCenter"}])
    r = (result(o).get("objects") or [{}])[0]
    check("text_set MTEXT changed rotation, width, spacing, mask, justification",
          near(r.get("rotationDeg"), 90) and {"width", "line spacing", "background mask", "justification"} <= set(r.get("changed", [])), str(r))
    o = edit("text_set refuses width_factor on MTEXT", [{"op": "text_set", "handle": mh, "width_factor": 0.8}], must=False)
    check("text_set refuses width_factor on MTEXT", refused(o, "single-line TEXT"), str(o.get("error"))[:200])
    o = edit("fixture: a line", [{"op": "draw_line", "start": [x, y - 10, 0], "end": [x + 10, y - 10, 0]}])
    o = edit("text_set refuses a line", [{"op": "text_set", "handle": result(o).get("handle"), "rotation_deg": 10}], must=False)
    check("text_set refuses a non-text object", refused(o, "is not TEXT"), str(o.get("error"))[:200])


# ---------------------------------------------------------------- A: label_set
def label_pack():
    o = edit("fixture: a station-offset label", [{"op": "labels_place", "labels": [{"kind": "station_offset", "alignment": AL, "at": [ox + 60, oy + 10]}]}])
    handles = ((result(o).get("labels") or [{}])[0]).get("handles") or []
    if not handles:
        check("label fixture placed", False, str(result(o))[:300])
        return
    h = handles[0]
    o = edit("label_set rotation 45, location, flipped (not supported here: skipped)", [
        {"op": "label_set", "handle": h, "rotation_deg": 45, "location": [ox + 70, oy + 25], "flipped": True}])
    r = (result(o).get("labels") or [{}])[0]
    check("label_set moved the label", r.get("location", [0])[0] == ox + 70 and r.get("location", [0, 0])[1] == oy + 25, str(r)[:300])
    o = edit("label_set pinned: puts it back on its anchor", [{"op": "label_set", "handle": h, "pinned": True}])
    pinned_at = ((result(o).get("labels") or [{}])[0]).get("location")
    check("label_set pinned the label (back on its anchor)", pinned_at is not None and pinned_at[0] != ox + 70, str(pinned_at))
    o = edit("label_set location on a pinned label is refused", [{"op": "label_set", "handle": h, "location": [ox + 75, oy + 30]}], must=False)
    check("label_set refuses to move a pinned label (asks for pinned: false)", refused(o, "pinned: false"), str(o.get("error"))[:200])
    o = edit("label_set location + pinned: true is refused", [{"op": "label_set", "handle": h, "location": [ox + 75, oy + 30], "pinned": True}], must=False)
    check("label_set refuses location with pinned: true", refused(o, "cannot be combined"), str(o.get("error"))[:200])
    o = edit("label_set unpin and move in one call", [{"op": "label_set", "handle": h, "pinned": False, "location": [ox + 75, oy + 30]}])
    r = (result(o).get("labels") or [{}])[0]
    check("label_set pinned: false + location moves it", r.get("location", [0])[0] == ox + 75, str(r)[:300])
    if not near(r.get("rotationDeg"), 45, 0.01):
        note("label_set rotation kept by the label's style", str(warnings(o))[:200])
    comps = r.get("components") or []
    check("label_set lists the label's text components", bool(comps), str(comps))
    if comps:
        o = edit("label_set text override on the first component", [
            {"op": "label_set", "handle": h, "texts": [{"component": comps[0], "text": f"OVERRIDE {tag}"}]}])
        check("label_set overrode a text component", any("text" in c for c in ((result(o).get("labels") or [{}])[0]).get("changed", [])))
    o = edit("label_set unknown component refused with the list", [
        {"op": "label_set", "handle": h, "texts": [{"component": "nope", "text": "x"}]}], must=False)
    check("label_set refuses an unknown component and names the real ones", refused(o, "Its components"), str(o.get("error"))[:200])
    o = edit("label_set reset all", [{"op": "label_set", "handle": h, "reset": "all", "clear_overrides": True}])
    o2 = edit("fixture: a line for label_set refusal", [{"op": "draw_line", "start": [ox, oy + 600, 0], "end": [ox + 5, oy + 600, 0]}])
    o = edit("label_set refuses a line", [{"op": "label_set", "handle": result(o2).get("handle"), "pinned": True}], must=False)
    check("label_set refuses a non-label", refused(o, "not a single Civil 3D label"), str(o.get("error"))[:200])


# ---------------------------------------------------------------- A: alignment_geometry_edit
def alignment_pack():
    ag = f"AG {tag}"
    x, y = ox, oy + 800
    edit("fixture: alignment with 4 PIs (radius 50), surface profile", [
        {"op": "alignment_create", "name": ag, "points": [[x, y], [x + 200, y], [x + 350, y + 120], [x + 550, y + 120]], "radius": 50},
        {"op": "profile_from_surface", "alignment": ag, "surface": EG, "name": f"{ag} EG"}])
    geo = read("get_alignment_geometry", quiet=True, alignment=ag)
    o = read("list_alignments", quiet=True)
    al = next((a for a in o.get("alignments", []) if a.get("name") == ag), {})
    if al.get("handle"):
        edit("fixture: start station 1000 (property_set)", [{"op": "property_set", "handle": al["handle"], "properties": {"reference_point_station": 1000}}])
    o = edit("alignment_geometry_edit: radius 80 at PI 2, move PI 3, insert a PI, delete it again, remove the curve at PI 3", [
        {"op": "alignment_geometry_edit", "alignment": ag, "edits": [
            {"action": "set_curve", "pi": 2, "radius": 80},
            {"action": "move_pi", "pi": 3, "to": [x + 360, y + 140]},
            {"action": "insert_pi", "after": 3, "at": [x + 450, y + 160], "radius": 40},
            {"action": "delete_pi", "pi": 4},
            {"action": "remove_curve", "pi": 3}]}])
    r = result(o)
    pis = (r.get("after") or {}).get("pis") or []
    check("alignment_geometry_edit: 4 PIs, radius 80 at PI 2, no curve at PI 3, PI 3 moved",
          len(pis) == 4 and near((pis[1].get("curve") or {}).get("radius"), 80) and pis[2].get("curve") is None
          and pis[2]["at"] == [x + 360, y + 140], json.dumps(pis)[:400])
    check("alignment_geometry_edit kept the starting station",
          near((r.get("after") or {}).get("startStation"), (r.get("before") or {}).get("startStation")), str(r.get("after"))[:200])
    check("alignment_geometry_edit lists the dependent profile", f"{ag} EG" in json.dumps(r.get("dependents")), str(r.get("dependents")))
    geo2 = read("get_alignment_geometry", quiet=True, alignment=ag)
    check("get_alignment_geometry sees the new geometry", geo2.get("length") != geo.get("length"), f"{geo.get('length')} -> {geo2.get('length')}")
    o = edit("alignment_geometry_edit: spirals 20 / 20 on the curve at PI 2", [
        {"op": "alignment_geometry_edit", "alignment": ag, "edits": [{"action": "set_curve", "pi": 2, "spiral_in": 20}]}])
    c2 = ((result(o).get("after") or {}).get("pis") or [{}, {}])[1].get("curve") or {}
    check("set_curve spiral_in 20 (spiral_out follows)", near(c2.get("spiralIn"), 20) and near(c2.get("spiralOut"), 20), str(c2))
    o = edit("alignment_geometry_edit: replace with 3 PIs and radius 100", [
        {"op": "alignment_geometry_edit", "alignment": ag, "points": [[x, y], [x + 300, y + 50], [x + 600, y]], "radius": 100}])
    pis = (result(o).get("after") or {}).get("pis") or []
    check("replace: 3 PIs, radius 100", len(pis) == 3 and near((pis[1].get("curve") or {}).get("radius"), 100), json.dumps(pis)[:300])
    o = edit("alignment_geometry_edit: a radius too large is refused, nothing changes", [
        {"op": "alignment_geometry_edit", "alignment": ag, "edits": [{"action": "set_curve", "pi": 2, "radius": 50000}]}], must=False)
    check("a curve that does not fit is refused (rolled back)", refused(o, "not fit"), str(o.get("error"))[:200])
    edit("fixture: offset alignment", [{"op": "alignment_offset_create", "name": f"OFF {tag}", "parent": ag, "offset": 5}])
    o = edit("alignment_geometry_edit refuses an offset alignment", [
        {"op": "alignment_geometry_edit", "alignment": f"OFF {tag}", "edits": [{"action": "remove_curve", "pi": 2}]}], must=False)
    check("offset alignment refused", refused(o, "follows its parent"), str(o.get("error"))[:200])


# ---------------------------------------------------------------- B: styles
def style_pack():
    pvs = [s["name"] for s in read("list_styles", quiet=True, kind="profile_view").get("styles", [])]
    if not pvs:
        check("profile view styles exist", False)
        return
    pvn = f"PV style {tag}"
    edit("fixture: copy a profile view style", [{"op": "style_copy", "kind": "profile_view", "name": pvs[0], "new_name": pvn}])
    g = read("get_style", quiet=True, kind="profile_view", name=pvn)
    st = g.get("settable") or {}
    show("get_style settable (profile view, first 60)", dict(list(st.items())[:60]), 6000)
    check("get_style lists settable paths of a profile view style",
          "graph_style.vertical_exaggeration" in st and any(k.startswith("bottom_axis.major_tick_style.") for k in st), str(len(st)))
    o = edit("style_set: vertical exaggeration 5, bottom major ticks 50, left axis title", [
        {"op": "style_set", "kind": "profile_view", "name": pvn, "values": {
            "graph_style.vertical_exaggeration": 5, "bottom_axis.major_tick_style.interval": 50,
            "left_axis.title_style.text": f"ELEVATION {tag}"}}])
    st2 = read("get_style", quiet=True, kind="profile_view", name=pvn, filter="axis").get("settable") or {}
    st3 = read("get_style", quiet=True, kind="profile_view", name=pvn, filter="vertical_exaggeration").get("settable") or {}
    check("style_set values read back", near(st3.get("graph_style.vertical_exaggeration"), 5)
          and near(st2.get("bottom_axis.major_tick_style.interval"), 50) and st2.get("left_axis.title_style.text") == f"ELEVATION {tag}",
          f"{st3} {st2.get('bottom_axis.major_tick_style.interval')} {st2.get('left_axis.title_style.text')}")
    edit("profile_view_set: use the edited style", [{"op": "profile_view_set", "profile_view": PV, "style": pvn}])
    o = edit("style_set unknown path refused with the choices", [
        {"op": "style_set", "kind": "profile_view", "name": pvn, "values": {"graph_style.nope": 1}}], must=False)
    check("style_set refuses an unknown path and lists what is there", refused(o, "no property 'nope'"), str(o.get("error"))[:200])

    sss = [s["name"] for s in read("list_styles", quiet=True, kind="surface").get("styles", [])]
    sn = f"Surface style {tag}"
    edit("fixture: copy a surface style", [{"op": "style_copy", "kind": "surface", "name": sss[0], "new_name": sn}])
    edit("style_set surface contours 5 / 1", [{"op": "style_set", "kind": "surface", "name": sn, "values": {
        "contour_style.major_contour_interval": 5, "contour_style.minor_contour_interval": 1}}])
    st = read("get_style", quiet=True, kind="surface", name=sn, filter="contour_interval").get("settable") or {}
    check("surface contour intervals read back 5 / 1", near(st.get("contour_style.major_contour_interval"), 5)
          and near(st.get("contour_style.minor_contour_interval"), 1), str(st))
    disp = read("get_style", quiet=True, kind="surface", name=sn, properties=False).get("display") or []
    show("get_style display (surface)", disp[:30], 4000)
    plan = [d for d in disp if d.get("part") == "display" and d.get("view") == "plan" and d.get("component")]
    check("get_style lists plan display components of a surface style", len(plan) >= 4, str(len(plan)))
    names = [d["component"] for d in plan]
    tri = next((n for n in names if "triang" in n.lower()), names[0] if names else None)
    maj = next((n for n in names if "major" in n.lower()), None)
    comps = [{"component": tri, "visible": False}]
    if maj:
        comps.append({"component": maj, "visible": True, "color": 1})
    o = edit("style_display_set: hide triangles, major contours red", [{"op": "style_display_set", "kind": "surface", "name": sn, "components": comps}])
    rows = result(o).get("components") or []
    check("style_display_set applied (triangles hidden)", any(r.get("component") == tri and (r.get("now") or {}).get("visible") is False for r in rows), str(rows)[:400])
    edit("object_set: the surface uses the edited style", [{"op": "object_set", "kind": "surface", "name": EG, "style": sn}])
    o = edit("style_display_set refuses a hatch value on a display component", [
        {"op": "style_display_set", "kind": "surface", "name": sn, "components": [{"component": tri, "pattern": "ANSI31"}]}], must=False)
    check("style_display_set refuses pattern on part display", refused(o, "hatch"), str(o.get("error"))[:200])

    # label style components
    for kind in ("point_label", "pipe_label", "structure_label"):
        ls = [s["name"] for s in read("list_styles", quiet=True, kind=kind).get("styles", [])]
        if ls:
            break
    if not ls:
        note("label_style_edit skipped: no label styles")
        return
    lsn = f"LS {tag}"
    edit(f"fixture: copy a {kind} style", [{"op": "style_copy", "kind": kind, "name": ls[0], "new_name": lsn}])
    comps = [c for c in read("get_style", quiet=True, kind=kind, name=lsn).get("components", []) if c.get("type") == "Text"]
    if not comps:
        note(f"label_style_edit: {ls[0]} has no text components")
    else:
        o = edit("label_style_edit: height 3 mm, colour 3, add a text component", [
            {"op": "label_style_edit", "kind": kind, "name": lsn,
             "components": [{"name": comps[0]["name"], "height": 3, "color": 3}],
             "add": [{"name": f"MCP {tag}", "text": "MCP TEST", "height": 2}]}])
        g = read("get_style", quiet=True, kind=kind, name=lsn).get("components", [])
        c0 = next((c for c in g if c.get("name") == comps[0]["name"]), {})
        check("label_style_edit: height 0.003 and the new component", near(c0.get("height"), 0.003, 1e-6) and any(c.get("name") == f"MCP {tag}" for c in g), str(g)[:400])
        o = edit("label_style_edit: remove the added component", [
            {"op": "label_style_edit", "kind": kind, "name": lsn, "components": [{"name": f"MCP {tag}", "remove": True}]}])

    # style_transfer: export into a saved copy of this drawing, then import from it
    copy = OUT / f"v027_styles_mcp_test_{tag}.dwg"
    edit("fixture: save a copy of the drawing (the style file)", [{"op": "drawing_save", "path": str(copy), "copy": True}])
    new_style = f"Exported {tag}"
    edit("fixture: a new profile view style after the copy", [{"op": "style_copy", "kind": "profile_view", "name": pvn, "new_name": new_style}])
    o = edit("style_transfer export the new style into the copy", [
        {"op": "style_transfer", "direction": "export", "file": str(copy), "kind": "profile_view", "names": [new_style]}])
    o = edit("style_transfer import it back (already here: kept)", [
        {"op": "style_transfer", "direction": "import", "file": str(copy), "kind": "profile_view", "names": [new_style]}])
    check("style_transfer: the copy contains the exported style", new_style in json.dumps(result(o).get("alreadyHere")), str(result(o))[:300])
    o = edit("style_transfer import a style the file does not have", [
        {"op": "style_transfer", "direction": "import", "file": str(copy), "kind": "profile_view", "names": [f"missing {tag}"]}], must=False)
    check("style_transfer refuses a missing style", refused(o, "has no profile_view style"), str(o.get("error"))[:200])
    globals()["STYLE_FILE"] = copy


# ---------------------------------------------------------------- C: geometry editing
def geometry_pack():
    x, y = ox + 1000, oy
    o = edit("fixture: line, polyline, arc, lines to join, text", [
        {"op": "draw_line", "start": [x, y, 0], "end": [x + 100, y, 0]},
        {"op": "draw_polyline", "points": [[x, y + 50], [x + 50, y + 50], [x + 50, y + 100], [x + 100, y + 100]]},
        {"op": "draw_line", "start": [x, y + 200, 0], "end": [x + 50, y + 200, 0]},
        {"op": "draw_arc", "center": [x + 50, y + 220, 0], "radius": 20, "start_deg": 270, "end_deg": 0},
        {"op": "draw_line", "start": [x + 70, y + 220, 0], "end": [x + 70, y + 260, 0]},
        {"op": "draw_text", "text": f"MIRROR {tag}", "at": [x + 10, y + 300, 0], "height": 2.5}])
    ln, pl, l1, arc, l2, tx = (result(o, i).get("handle") for i in range(6))
    o = edit("entity_offset 5 to a side point", [{"op": "entity_offset", "handles": [ln], "distance": 5, "side": [x + 50, y + 20]}])
    off = (result(o).get("objects") or [{}])[0].get("handles") or []
    lines = ents("LINE", [x - 1, y + 4, x + 101, y + 6])
    check("entity_offset made one line at y+5", len(off) == 1 and len(lines) >= 1, str(lines)[:300])
    o = edit("entity_offset both sides, count 2", [{"op": "entity_offset", "handles": [pl], "distance": 2, "direction": "both", "count": 2}])
    check("entity_offset both x 2 = 4 polylines", result(o).get("created") == 4, str(result(o))[:200])
    o = edit("entity_explode the polyline", [{"op": "entity_explode", "handles": [pl]}])
    r = (result(o).get("objects") or [{}])[0]
    check("entity_explode: 3 segments, original erased", len(r.get("handles") or []) == 3 and r.get("erased") is True, str(r)[:300])
    o = edit("entity_join line + arc + line into a polyline", [{"op": "entity_join", "handle": l1, "handles": [arc, l2]}])
    r = result(o)
    check("entity_join made one polyline of 3 pieces", r.get("convertedToPolyline") is True and len(r.get("joined") or []) == 2, str(r)[:300])
    joined = r.get("handle")
    o = edit("entity_mirror line and text about x = x+150 (copies)", [{"op": "entity_mirror", "handles": [ln, tx], "from": [x + 150, y], "to": [x + 150, y + 10]}])
    check("entity_mirror made 2 copies", result(o).get("mirrored") == 2, str(result(o))[:200])
    t = [e for e in ents("TEXT", [x + 150, y + 290, x + 320, y + 310]) if f"MIRROR {tag}" in json.dumps(e)]
    check("mirrored text is on the far side and readable (rotation 0)", bool(t) and near((t[0].get("geometry") or {}).get("rotationDeg"), 0, 0.01), str(t[:1])[:300])
    o = edit("curve_break the line at x+30 and x+60", [{"op": "curve_break", "handle": ln, "at": [[x + 30, y], [x + 60, y]]}])
    check("curve_break: 3 pieces", len(result(o).get("pieces") or []) == 3, str(result(o))[:200])
    o = edit("fixture: line for a gap break", [{"op": "draw_line", "start": [x, y + 400, 0], "end": [x + 100, y + 400, 0]}])
    o = edit("curve_break between x+40 and x+60", [{"op": "curve_break", "handle": result(o).get("handle"), "between": [[x + 40, y + 400], [x + 60, y + 400]]}])
    r = result(o)
    check("curve_break between: 2 pieces kept, 1 removed", len(r.get("pieces") or []) == 2 and len(r.get("removedGap") or []) == 1, str(r)[:200])
    o = edit("fixture: short line and a wall", [
        {"op": "draw_line", "start": [x, y + 500, 0], "end": [x + 20, y + 500, 0]},
        {"op": "draw_line", "start": [x + 80, y + 480, 0], "end": [x + 80, y + 520, 0]}])
    sl, wall = result(o, 0).get("handle"), result(o, 1).get("handle")
    o = edit("curve_extend to the wall", [{"op": "curve_extend", "handle": sl, "boundary": wall}])
    check("curve_extend: length 20 -> 80", near(result(o).get("lengthAfter"), 80, 0.01), str(result(o)))
    o = edit("curve_extend to a point", [{"op": "curve_extend", "handle": sl, "to": [x - 10, y + 500], "end": "start"}])
    check("curve_extend start to x-10: length 90", near(result(o).get("lengthAfter"), 90, 0.01), str(result(o)))
    o = edit("fixture: polyline to edit", [{"op": "draw_polyline", "points": [[x, y + 600], [x + 50, y + 600], [x + 100, y + 600]]}])
    ph = result(o).get("handle")
    o = edit("polyline_edit insert, move, bulge, width, close", [{"op": "polyline_edit", "handle": ph, "edits": [
        {"action": "insert", "index": 1, "at": [x + 25, y + 610]},
        {"action": "move", "index": 3, "to": [x + 100, y + 620]},
        {"action": "bulge", "index": 0, "arc_deg": 90},
        {"action": "width", "width": 0.5}], "closed": True}])
    r = result(o)
    check("polyline_edit: 4 vertices, closed, bulge on vertex 0", r.get("vertices") == 4 and r.get("closed") is True
          and near((r.get("points") or [{}])[0].get("bulge"), math.tan(math.radians(90) / 4), 1e-4), str(r)[:300])
    o = edit("fixture: a circle to array", [{"op": "draw_circle", "center": [x, y + 700, 0], "radius": 2}])
    ch = result(o).get("handle")
    o = edit("entity_array rectangular 2 x 3", [{"op": "entity_array", "handles": [ch], "kind": "rectangular", "rows": 2, "columns": 3, "row_spacing": 10, "column_spacing": 10}])
    check("rectangular 2 x 3: 5 copies", result(o).get("created") == 5, str(result(o))[:200])
    o = edit("entity_array polar 6", [{"op": "entity_array", "handles": [ch], "kind": "polar", "center": [x + 50, y + 700], "count": 6}])
    check("polar 6: 5 copies", result(o).get("created") == 5, str(result(o))[:200])
    if joined:
        o = edit("entity_array along the joined polyline every 10", [{"op": "entity_array", "handles": [ch], "kind": "path", "path": joined, "spacing": 10}])
        check("path array made copies", (result(o).get("created") or 0) >= 5, str(result(o))[:200])
    o = edit("entity_offset refuses a Civil 3D object", [{"op": "entity_offset", "handles": [read("list_alignments", quiet=True)["alignments"][0]["handle"]], "distance": 1, "direction": "positive"}], must=False)
    check("entity_offset refuses Civil 3D objects", refused(o, "plain AutoCAD"), str(o.get("error"))[:200])


# ---------------------------------------------------------------- D: properties and display
def display_pack():
    x, y = ox + 1500, oy
    o = edit("fixture: line, hatch, table", [
        {"op": "draw_line", "start": [x, y, 0], "end": [x + 50, y, 0]},
        {"op": "draw_hatch", "points": [[x, y + 10], [x + 40, y + 10], [x + 40, y + 40], [x, y + 40]], "pattern": "SOLID"},
        {"op": "draw_table", "at": [x, y + 200, 0], "rows": [["A", "B", "C"], ["1", "2", "3"], ["4", "5", "6"]], "title": f"T {tag}"}])
    ln, ha, tb = (result(o, i).get("handle") for i in range(3))
    edit("entity_set lineweight 0.35, transparency 50, linetype scale 2, colour bylayer", [
        {"op": "entity_set", "handles": [ln], "lineweight": 0.35, "transparency": 50, "linetype_scale": 2, "color": "bylayer"}])
    o = edit("entity_set lineweight 5 mm refused", [{"op": "entity_set", "handles": [ln], "lineweight": 5}], must=False)
    check("entity_set refuses a lineweight outside AutoCAD's range", refused(o, "outside"), str(o.get("error"))[:200])
    edit("draw_order: hatch to back", [{"op": "draw_order", "handles": [ha], "to": "back"}])
    edit("draw_order: line above the hatch", [{"op": "draw_order", "handles": [ln], "to": "above", "reference": ha}])
    o = edit("hatch_set ANSI31 scale 2 angle 45", [{"op": "hatch_set", "handles": [ha], "pattern": "ANSI31", "scale": 2, "angle_deg": 45}])
    r = (result(o).get("hatches") or [{}])[0]
    check("hatch_set: ANSI31, scale 2, angle 45", r.get("pattern") == "ANSI31" and near(r.get("scale"), 2) and near(r.get("angleDeg"), 45), str(r))
    o = edit("table_set: cells, insert a row, delete a column", [{"op": "table_set", "handle": tb,
        "cells": [{"row": 2, "column": 0, "text": f"X {tag}"}], "insert_rows": [{"at": 3, "count": 1}], "delete_columns": [{"at": 2}]}])
    r = result(o)
    check("table_set: 5 rows, 2 columns", r.get("rows") == 5 and r.get("columns") == 2, str(r))
    lay = f"VP {tag}"
    edit("fixture: layout with a viewport, a layer", [
        {"op": "layout_create", "name": lay},
        {"op": "viewport_create", "layout": lay, "at": [150, 100], "width": 200, "height": 150, "window": [ox - 50, oy - 50, ox + 450, oy + 200]},
        {"op": "layer_create", "name": f"VPL {tag}", "color": 7}])
    vps = [v for v in (read("list_viewports", quiet=True).get("viewports") or []) if v.get("layout") == lay]
    if not vps:
        check("viewport found", False)
        return
    o = edit("layer_viewport_set colour 1, lineweight 0.5 in that viewport", [
        {"op": "layer_viewport_set", "viewport": vps[0]["handle"], "layers": [f"VPL {tag}"], "color": 1, "lineweight": 0.5}])
    r = (result(o).get("layers") or [{}])[0]
    check("layer_viewport_set: overridden, colour 1", r.get("overridden") is True and r.get("color") == 1, str(r))
    o = edit("layer_viewport_set reset", [{"op": "layer_viewport_set", "viewport": vps[0]["handle"], "layers": [f"VPL {tag}"], "reset": True}])
    check("layer_viewport_set reset removes the overrides", ((result(o).get("layers") or [{}])[0]).get("overridden") is False, str(result(o))[:200])


# ---------------------------------------------------------------- F: drafting extras
def drafting_pack():
    x, y = ox + 2000, oy
    o = edit("fixture: circle r 10, arc r 20 (90 deg)", [
        {"op": "draw_circle", "center": [x, y, 0], "radius": 10},
        {"op": "draw_arc", "center": [x + 100, y, 0], "radius": 20, "start_deg": 0, "end_deg": 90}])
    ci, ar = result(o, 0).get("handle"), result(o, 1).get("handle")
    o = edit("dimensions: rotated, radial, diametric, angular, angular_lines, arc_length, ordinate", [
        {"op": "draw_dimension", "type": "rotated", "from": [x, y + 50], "to": [x + 30, y + 90], "line_at": [x, y + 100], "angle_deg": 30},
        {"op": "draw_dimension", "type": "radial", "handle": ci, "angle_deg": 30},
        {"op": "draw_dimension", "type": "diametric", "handle": ci},
        {"op": "draw_dimension", "type": "angular", "center": [x + 200, y], "from": [x + 220, y], "to": [x + 200, y + 20], "arc_at": [x + 212, y + 12]},
        {"op": "draw_dimension", "type": "angular_lines", "line1": [[x + 300, y], [x + 330, y]], "line2": [[x + 300, y], [x + 320, y + 20]], "arc_at": [x + 325, y + 8]},
        {"op": "draw_dimension", "type": "arc_length", "handle": ar, "arc_at": [x + 117, y + 17]},
        {"op": "draw_dimension", "type": "ordinate", "at": [x + 400, y], "leader_end": [x + 400, y - 20], "axis": "x"}])
    m = [result(o, i).get("measurement") for i in range(7)]
    rot = 30 * math.pi / 180
    exp_rot = abs(30 * math.cos(rot) + 40 * math.sin(rot))
    check("dimension measurements (rotated, r, d, 90, 45, arc, x)",
          near(m[0], exp_rot, 0.01) and near(m[1], 10) and near(m[2], 20) and near(m[3], 90, 0.01) and near(m[4], 45, 0.01)
          and near(m[5], 20 * math.pi / 2, 0.01) and near(m[6], x + 400), str(m))
    o = edit("draw_xline, ray, mline, solid", [
        {"op": "draw_xline", "through": [x, y + 300], "angle_deg": 45},
        {"op": "draw_xline", "through": [x, y + 300], "to": [x + 10, y + 300], "ray": True},
        {"op": "draw_mline", "points": [[x, y + 400], [x + 100, y + 400], [x + 150, y + 450]], "scale": 7.3},
        {"op": "draw_solid", "points": [[x, y + 500], [x + 10, y + 500], [x + 10, y + 510], [x, y + 510]]}])
    check("xline 45 deg, ray, mline, solid", result(o, 0).get("type") == "XLINE" and result(o, 1).get("type") == "RAY"
          and near(result(o, 2).get("scale"), 7.3) and result(o, 3).get("corners") == 4, str([result(o, i) for i in range(4)])[:300])
    sf = globals().get("STYLE_FILE")
    if not sf or not Path(sf).exists():
        note("xref overlay / clip skipped: no copy of the drawing to reference")
        return
    o = edit("xref_attach overlay (the saved copy), rotated 10", [{"op": "xref_attach", "path": str(sf), "name": f"XR {tag}", "at": [x + 5000, y, 0], "overlay": True, "rotation_deg": 10}])
    xh = result(o).get("handle")
    check("xref overlaid", result(o).get("type") == "overlay", str(result(o)))
    if xh:
        o = edit("xref_clip rectangle", [{"op": "xref_clip", "handle": xh, "rectangle": [x + 5000, y, x + 5400, y + 300]}])
        check("xref_clip applied", result(o).get("clipped") is True, str(result(o)))
        o = edit("xref_clip polygon replaces the rectangle", [{"op": "xref_clip", "handle": xh, "points": [[x + 5000, y], [x + 5200, y], [x + 5100, y + 200]]}])
        check("xref_clip replaced with a polygon", result(o).get("vertices") == 3, str(result(o)))
        o = edit("xref_clip inverted is refused (not in the API)", [
            {"op": "xref_clip", "handle": xh, "points": [[x + 5000, y], [x + 5200, y], [x + 5100, y + 200]], "inverted": True}], must=False)
        check("xref_clip refuses inverted with the XCLIP hint", refused(o, "Invert clip"), str(o.get("error"))[:200])
        o = edit("xref_clip remove", [{"op": "xref_clip", "handle": xh, "remove": True}])
        check("xref_clip removed", result(o).get("removed") is True, str(result(o)))
        edit("fixture: detach the xref", [{"op": "xref_detach", "names": [f"XR {tag}"]}], must=False)


# ---------------------------------------------------------------- E: publish_pdf (saves the drawing as a test copy)
def pdf_sizes(path):
    data = Path(path).read_bytes()
    boxes = re.findall(rb"/MediaBox\s*\[\s*([\d.\-]+)\s+([\d.\-]+)\s+([\d.\-]+)\s+([\d.\-]+)", data)
    return [tuple(sorted((round((float(b[2]) - float(b[0])) * 25.4 / 72), round((float(b[3]) - float(b[1])) * 25.4 / 72)))) for b in boxes]


def publish_pack():
    global TARGET
    a1, a3 = f"A1 {tag}", f"A3 {tag}"
    edit("fixture: an A1 and an A3 layout (DWG To PDF)", [
        {"op": "layout_create", "name": a1},
        {"op": "page_setup_set", "layout": a1, "device": "DWG To PDF.pc3", "paper": "ISO full bleed A1", "scale": "1:1"},
        {"op": "draw_polyline", "points": [[10, 10], [831, 10], [831, 584], [10, 584]], "closed": True, "layout": a1},
        {"op": "layout_create", "name": a3},
        {"op": "page_setup_set", "layout": a3, "device": "DWG To PDF.pc3", "paper": "ISO full bleed A3", "scale": "1:1"},
        {"op": "draw_polyline", "points": [[10, 10], [410, 10], [410, 287], [10, 287]], "closed": True, "layout": a3}])
    pdf = OUT / f"v027_publish_{tag}.pdf"
    o = edit("publish_pdf refused while the drawing was never saved", [{"op": "publish_pdf", "path": str(pdf), "layouts": [a1, a3]}], must=False)
    check("publish_pdf needs a saved drawing", refused(o, "save the drawing"), str(o.get("error"))[:200])
    dwg = OUT / f"v027_mcp_test_{tag}.dwg"
    edit("save the drawing AS a test copy", [{"op": "drawing_save", "path": str(dwg)}])
    TARGET = call("get_drawing_info", {}).get("target")
    o = edit("publish_pdf A1 + A3 into one PDF", [{"op": "publish_pdf", "path": str(pdf), "layouts": [a1, a3], "overwrite": True}])
    sizes = pdf_sizes(pdf) if pdf.exists() else []
    check("one PDF with an A1 page and an A3 page", sorted(sizes) == [(297, 420), (594, 841)], f"{sizes} {o.get('error') or ''}")
    note("LOOK at the PDF: page 1 A1 border, page 2 A3 border, each 10 mm inside the paper edge", str(pdf))


for fn in (text_pack, label_pack, alignment_pack, style_pack, geometry_pack, display_pack, drafting_pack, publish_pack):
    run(fn)

print()
fails = [k for k, v in RESULTS.items() if v == "FAIL"]
passed = sum(1 for v in RESULTS.values() if v == "PASS")
print(f"{passed} / {passed + len(fails)} PASS ({sum(1 for v in RESULTS.values() if v == 'INFO')} INFO)")
print("ALL PASS" if not fails else "FAILED: " + "; ".join(fails))
