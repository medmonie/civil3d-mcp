"""Live test (run_styles_live.bat): assembly styles, alignment label styles, and the dragged state and leader of label styles.

Run it in a NEW unsaved METRIC drawing (DrawingN from the metric template, after MCPALLOW). It changes styles of that
scratch drawing only and does not save it; quit Civil 3D with "No" afterwards. Output: tests\\results\\styles.txt
"""
import json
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
tag = uuid.uuid4().hex[:4]
ox, oy = 50000.0, 50000.0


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


def refused(title, ops, needle):
    out = edit(title, ops, must=False)
    err = str(out.get("error") or out.get("exception") or "")
    check(title + " (refused)", out.get("applied") is False and needle.lower() in err.lower(), err[:200])


def result(out, i=0):
    try:
        return out["results"][i]["result"]
    except (KeyError, IndexError, TypeError):
        return {}


def styles(kind):
    return [s.get("name") for s in read("list_styles", kind=kind).get("styles", [])]


# ---------------------------------------------------------------- assembly styles
asm_styles, code_sets = styles("assembly"), styles("code_set")
check("list_styles kind assembly", len(asm_styles) >= 1, asm_styles)
st, cs = asm_styles[-1], code_sets[-1] if code_sets else None
ops = {"op": "assembly_create", "name": f"ASM {tag}", "at": [ox, oy], "style": st,
       "subassemblies": [{"class": "BasicLane", "side": "Right"}]}
if cs:
    ops["code_set_style"] = cs
out = edit("assembly_create with style and code set style", [ops])
r = result(out)
check("assembly style set", r.get("style") == st, r)
if cs:
    check("assembly code set style set", r.get("codeSetStyle") == cs, r)
refused("assembly_create with an unknown style", [{"op": "assembly_create", "name": f"ASM2 {tag}", "at": [ox, oy + 50],
                                                   "style": "NOPE", "subassemblies": [{"class": "BasicLane"}]}], "NOPE")
names = [a.get("name") for a in read("list_assemblies").get("assemblies", [])]
check("refused assembly left nothing behind", f"ASM2 {tag}" not in names, names)
if len(asm_styles) > 1:
    out = edit("object_set assembly style", [{"op": "object_set", "kind": "assembly", "name": f"ASM {tag}", "style": asm_styles[0]}])
refused("object_set assembly with an unknown style", [{"op": "object_set", "kind": "assembly", "name": f"ASM {tag}", "style": "NOPE"}], "NOPE")

# ---------------------------------------------------------------- alignment label style kinds
kinds = ["alignment_major_station_label", "alignment_minor_station_label", "alignment_geometry_point_label",
         "alignment_station_equation_label", "alignment_design_speed_label", "alignment_superelevation_label",
         "alignment_cant_label", "alignment_station_offset_label", "alignment_line_label", "alignment_curve_label",
         "alignment_spiral_label", "alignment_tangent_intersection_label", "alignment_pi_label",
         "alignment_vertical_geometry_point_label"]
counts = {}
for k in kinds:
    got = read("list_styles", kind=k)
    counts[k] = len(got.get("styles", [])) if "_error" not in got else got["_error"][:80]
check("all 14 alignment label kinds readable", all(isinstance(v, int) for v in counts.values()), counts)
check("major station and geometry point styles exist",
      counts.get("alignment_major_station_label", 0) >= 1 and counts.get("alignment_geometry_point_label", 0) >= 1, counts)

# ---------------------------------------------------------------- dragged state and leader
major = styles("alignment_major_station_label")[0]
before = read("get_style", kind="alignment_major_station_label", name=major)
check("get_style shows the dragged state", "draggedState" in (before.get("dragged") or {}), str(before.get("dragged"))[:300])
ds = {"display": "stacked_text", "border": True, "border_type": "circular", "background_mask": True, "gap": 1.5,
      "text_height": 3, "max_text_width": 50, "leader_attachment": "middle", "leader_justification": False, "color": 1}
ld = {"visible": True, "shape": "spline", "arrowhead_size": 2.5, "color": 3}
edit("label_style_edit dragged_state + leader (alignment major station)",
     [{"op": "label_style_edit", "kind": "alignment_major_station_label", "name": major, "dragged_state": ds, "leader": ld}])
after = read("get_style", kind="alignment_major_station_label", name=major).get("dragged") or {}
d, l = after.get("draggedState") or {}, after.get("leader") or {}
check("dragged display stacked text", d.get("display") == "stacked_text", d)
check("dragged border circular, on", d.get("border") is True and d.get("borderType") == "Circular", d)
check("dragged background mask on", d.get("backgroundMask") is True, d)
check("dragged gap / text height / max width in mm", (d.get("gap"), d.get("textHeight"), d.get("maxTextWidth")) == (1.5, 3.0, 50.0), d)
check("dragged leader attachment middle", d.get("leaderAttachment") == "LeaderMiddle", d)
check("leader spline, visible, arrowhead 2.5 mm", l.get("shape") == "Spline" and l.get("visible") is True and l.get("arrowheadSize") == 2.5, l)
refused("dragged_state with an unknown setting", [{"op": "label_style_edit", "kind": "alignment_major_station_label", "name": major,
                                                   "dragged_state": {"bogus": 1}}], "bogus")
refused("leader with an unknown setting", [{"op": "label_style_edit", "kind": "alignment_major_station_label", "name": major,
                                            "leader": {"arrow": 1}}], "arrow")
edit("dragged state back to composed", [{"op": "label_style_edit", "kind": "alignment_major_station_label", "name": major,
                                         "dragged_state": {"display": "composed"}}])
d2 = (read("get_style", kind="alignment_major_station_label", name=major).get("dragged") or {}).get("draggedState") or {}
check("dragged display composed again", d2.get("display") == "composed", d2)

# another kind: point labels
pl = styles("point_label")
if pl:
    edit("label_style_edit dragged_state on a point label style",
         [{"op": "label_style_edit", "kind": "point_label", "name": pl[0], "dragged_state": {"display": "stacked_text", "border": True}}])
    dp = (read("get_style", kind="point_label", name=pl[0]).get("dragged") or {}).get("draggedState") or {}
    check("point label dragged state read back", dp.get("display") == "stacked_text" and dp.get("border") is True, dp)

# ---------------------------------------------------------------- a dragged station label uses it
out = edit("fixture: alignment with station labels", [
    {"op": "alignment_create", "name": f"AL {tag}", "points": [[ox, oy + 200], [ox + 200, oy + 200]]},
    {"op": "alignment_labels_add", "alignment": f"AL {tag}", "major_interval": 50}])
gh = next((g.get("handle") for g in result(out, 1).get("labelGroups", [])), None)
if gh:
    g = read("get_label_group", handle=gh)
    m = (g.get("members") or [{}])
    if len(m) > 1 and m[1].get("location"):
        loc = m[1]["location"]
        edit("drag one station label", [{"op": "label_group_member_set", "handle": gh, "indexes": [1], "location": [loc[0] + 10, loc[1] + 10]}])
        m2 = read("get_label_group", handle=gh).get("members") or []
        check("the moved station label reports dragged", len(m2) > 1 and m2[1].get("dragged") is True, m2[1] if len(m2) > 1 else m2)
    else:
        note("station label group has no second label", g)
else:
    note("no label group handle returned", result(out))

passed = sum(v == "PASS" for v in RESULTS.values())
failed = [k for k, v in RESULTS.items() if v == "FAIL"]
print(f"\n{passed} / {passed + len(failed)} passed" + (f"; FAILED: {failed}" if failed else "; ALL PASS"), flush=True)
