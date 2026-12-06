"""Live test (run_style_kinds_live.bat): every Civil 3D style kind is reachable and editable through the style tools.

Drawings from other departments (road design in particular) come with styles the MCP could not edit: profile and view
label styles, the labels of assembly codes (link, marker, shape), section and band styles, table styles. This test:
- list_styles on all kinds of catalog.STYLE_KINDS (none may fail);
- get_style on the first style of each kind that has one;
- label kinds named by the road department: copy the first style, change a text component's height with
  label_style_edit, read it back;
- object and view styles: copy, toggle a true / false value with style_set, read it back; hide a display component
  of a copied link style with style_display_set.

Run it in a NEW unsaved METRIC drawing (DrawingN from the metric template, after MCPALLOW). It changes styles of that
scratch drawing only and does not save it; quit Civil 3D with "No" afterwards. Output: tests\\results\\style_kinds.txt
"""
import sys
import uuid
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "server"))
import catalog  # noqa: E402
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
tag = uuid.uuid4().hex[:4]
KINDS = [k.strip() for k in catalog.STYLE_KINDS.split("|")]


def check(title, ok, detail=""):
    RESULTS[title] = "PASS" if ok else "FAIL"
    print(f"{RESULTS[title]:5} {title} {str(detail)[:300]}", flush=True)


def note(title, detail=""):
    RESULTS[title] = "INFO"
    print(f"INFO  {title} {str(detail)[:400]}", flush=True)


def read(method, **params):
    try:
        return call(method, {**params, "target": TARGET})
    except Exception as exc:     # noqa: BLE001
        return {"_error": str(exc)}


def edit(title, ops, must=True):
    try:
        out = call("edit", {"operations": ops, "target": TARGET, "request_id": str(uuid.uuid4())}, timeout=EDIT_TIMEOUT)
    except Exception as exc:     # noqa: BLE001
        out = {"applied": False, "exception": str(exc)}
    if must:
        check(title, out.get("applied") is True, str(out.get("error") or out.get("exception") or "")[:300])
    return out


def run(fn):
    try:
        fn()
    except Exception as exc:     # noqa: BLE001
        check(f"{fn.__name__} ran without a test-script error", False, f"{type(exc).__name__}: {exc}")


# ---------------------------------------------------------------- every kind lists and reads
FIRST: dict[str, str] = {}


def all_kinds():
    failed, empty = [], []
    for kind in KINDS:
        out = read("list_styles", kind=kind)
        if "_error" in out:
            failed.append(f"{kind}: {out['_error'][:120]}")
            continue
        names = [s.get("name") for s in out.get("styles", [])]
        if names:
            FIRST[kind] = names[0]
        else:
            empty.append(kind)
    check(f"list_styles works for all {len(KINDS)} kinds", not failed, "; ".join(failed))
    note("kinds with no style in the metric template", ", ".join(empty))
    bad = []
    for kind, first in FIRST.items():
        g = read("get_style", kind=kind, name=first)
        if "_error" in g:
            bad.append(f"{kind} '{first}': {g['_error'][:120]}")
    check(f"get_style reads the first style of all {len(FIRST)} kinds that have one", not bad, "; ".join(bad))


# ---------------------------------------------------------------- label styles: copy, edit a text height, read back
LABEL_KINDS = [
    "profile_major_station_label", "profile_minor_station_label", "profile_horizontal_geometry_point_label",
    "profile_grade_break_label", "profile_line_label", "profile_curve_label",
    "profile_view_depth_label", "profile_view_station_elevation_label",
    "section_view_grade_label", "section_view_offset_elevation_label",
    "section_major_offset_label", "section_grade_break_label", "section_segment_label", "section_corridor_point_label",
    "link_label", "marker_label", "shape_label", "general_note_label", "sample_line_label",
    "surface_contour_label", "surface_spot_elevation_label", "pipe_crossing_profile_label",
]


def label_kinds():
    done, skipped = 0, []
    for kind in LABEL_KINDS:
        first = FIRST.get(kind)
        if not first:
            skipped.append(kind)
            continue
        copy = f"{kind} {tag}"[:60]
        out = edit(f"{kind}: style_copy", [{"op": "style_copy", "kind": kind, "name": first, "new_name": copy}])
        if out.get("applied") is not True:
            continue
        texts = [c for c in read("get_style", kind=kind, name=copy).get("components", []) if c.get("type") == "Text"]
        if not texts:
            note(f"{kind}: '{first}' has no text component to edit")
            continue
        edit(f"{kind}: label_style_edit height 2.5 mm", [{"op": "label_style_edit", "kind": kind, "name": copy,
                                                         "components": [{"name": texts[0]["name"], "height": 2.5}]}])
        back = next((c for c in read("get_style", kind=kind, name=copy).get("components", [])
                     if c.get("name") == texts[0]["name"]), {})
        check(f"{kind}: height reads back 0.0025", abs(float(back.get("height") or 0) - 0.0025) < 1e-6, back)
        done += 1
    note("label kinds edited", f"{done}; no style in the template: {', '.join(skipped)}")


# ---------------------------------------------------------------- object and view styles: style_set on a true / false value
OBJECT_KINDS = ["profile_view", "section_view", "superelevation_view", "section", "link", "shape", "marker",
                "code_set", "sample_line", "section_view_band_set", "band_sectional_data", "band_section_data",
                "view_frame", "match_line", "projection", "table_alignment_segment", "table_pipe"]


def object_kinds():
    for kind in OBJECT_KINDS:
        first = FIRST.get(kind)
        if not first:
            note(f"{kind}: no style in the template")
            continue
        copy = f"{kind} {tag}"[:60]
        out = edit(f"{kind}: style_copy", [{"op": "style_copy", "kind": kind, "name": first, "new_name": copy}])
        if out.get("applied") is not True:
            continue
        settable = read("get_style", kind=kind, name=copy, properties=True).get("settable") or {}
        flag = next(((p, v) for p, v in settable.items() if isinstance(v, bool)), None)
        if not flag:
            note(f"{kind}: no true / false value to toggle", f"{len(settable)} settable values")
            continue
        path, value = flag
        edit(f"{kind}: style_set {path} = {not value}", [{"op": "style_set", "kind": kind, "name": copy, "values": {path: not value}}])
        now = (read("get_style", kind=kind, name=copy, properties=True, filter=path).get("settable") or {}).get(path)
        check(f"{kind}: {path} reads back {not value}", now is (not value), now)


def display_component():
    first = FIRST.get("link")
    if not first:
        note("style_display_set on a link style: no link style in the template")
        return
    copy = f"link display {tag}"
    edit("link: style_copy for style_display_set", [{"op": "style_copy", "kind": "link", "name": first, "new_name": copy}])
    disp = read("get_style", kind="link", name=copy, properties=False).get("display") or []
    comp = next((d for d in disp if d.get("part") == "display" and d.get("view") in ("plan", "section", "model")), None)
    if not comp:
        note("link style has no display components listed", disp[:5])
        return
    view = comp["view"]
    ops = {"op": "style_display_set", "kind": "link", "name": copy, "view": view,
           "components": [{"visible": False} | ({"component": comp["component"]} if comp.get("component") else {})]}
    out = edit(f"link: style_display_set hide {comp.get('component') or 'component'} ({view})", [ops])
    rows = (out.get("results") or [{}])[0].get("result", {}).get("components") or []
    check("link: component reads back hidden", any((r.get("now") or {}).get("visible") is False for r in rows), rows[:2])


def unknown_kind():
    out = read("list_styles", kind="nope")
    check("an unknown kind is refused with the list", "_error" in out and "profile_grade_break_label" in out["_error"], out.get("_error", "")[:200])


for fn in (all_kinds, label_kinds, object_kinds, display_component, unknown_kind):
    run(fn)

print()
fails = [k for k, v in RESULTS.items() if v == "FAIL"]
passed = sum(1 for v in RESULTS.values() if v == "PASS")
print(f"{passed} / {passed + len(fails)} PASS ({sum(1 for v in RESULTS.values() if v == 'INFO')} INFO)")
print("ALL PASS" if not fails else "FAILED: " + "; ".join(fails))
