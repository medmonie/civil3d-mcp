"""Live test of Noor's patches as merged (run_noor.bat): list_entities area and centroid of closed polylines (straight
and arc edges, nearly closed, open), and profile_view_bands re-adding vertical-geometry rows after a band-set import
with their label settings kept.

Run it in a NEW drawing from the Civil 3D metric template (DrawingN, after MCPALLOW). Nothing is saved.
Output: tests\\results\\noor.txt
"""
import json
import math
import sys
import uuid
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "server"))
from bridge_client import EDIT_TIMEOUT, call  # noqa: E402

RESULTS: dict[str, str] = {}
TARGET = call("get_drawing_info", {}).get("target")
name = Path(call("ping").get("activeDrawing") or "").name.lower()
if not (name.startswith("drawing") or "mcp_test" in name):
    sys.exit(f"REFUSED: the active drawing is '{name}'. Run this in a new unsaved drawing (DrawingN).")
tag = uuid.uuid4().hex[:4]
ox, oy = 677000.0, 815000.0   # map-grid size coordinates, where raw sums lose precision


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


def poly(handle):
    ents = read("list_entities", quiet=True, type="LWPOLYLINE", limit=500).get("entities", [])
    return next((e for e in ents if e.get("handle") == handle), {})


def near(a, b, tol):
    return a is not None and abs(a - b) <= tol


# ---------------------------------------------------------------- 1. area and centroid
# 20 x 10 rectangle with its right edge a semicircle (bulge 1 on segment 1, counter-clockwise outline).
rect = [[ox, oy], [ox + 20, oy], [ox + 20, oy + 10], [ox, oy + 10]]
h_rect = result(edit("1a closed rectangle", [{"op": "layer_create", "name": f"NOOR {tag}"},
                                             {"op": "draw_polyline", "points": rect, "closed": True, "layer": f"NOOR {tag}"}]), 1).get("handle")
ac = show("rectangle areaCentroid", poly(h_rect).get("geometry", {}).get("areaCentroid") or {})
c = ac.get("centroid") or [None, None]
check("1b rectangle area 200", near(ac.get("area"), 200, 1e-4), str(ac.get("area")))
check("1c rectangle centroid at its middle (map coordinates, 0.1 mm)", near(c[0], ox + 10, 1e-4) and near(c[1], oy + 5, 1e-4), str(c))

edit("1d right edge made a semicircle", [{"op": "polyline_edit", "handle": h_rect, "edits": [{"action": "bulge", "index": 1, "bulge": 1}]}])
ac = show("arc outline areaCentroid", poly(h_rect).get("geometry", {}).get("areaCentroid") or {})
semi = math.pi * 25 / 2
area = 200 + semi
cx = (200 * 10 + semi * (20 + 4 * 5 / (3 * math.pi))) / area
c = ac.get("centroid") or [None, None]
check("1e arc edge counted exactly: area 200 + pi*25/2", near(ac.get("area"), area, 1e-3), f"{ac.get('area')} vs {area:.4f}")
check("1f arc edge counted exactly: centroid", near(c[0], ox + cx, 1e-3) and near(c[1], oy + 5, 1e-3), f"{c} vs {[ox + cx, oy + 5]}")
check("1g hasArcs reported", ac.get("hasArcs") is True)

edit("1h the same outline clockwise", [{"op": "draw_polyline", "points": rect[::-1], "closed": True, "layer": f"NOOR {tag}"}])
cw = [e for e in read("list_entities", quiet=True, type="LWPOLYLINE", layer=f"NOOR {tag}", limit=50).get("entities", []) if e.get("handle") != h_rect]
acw = (cw[0].get("geometry", {}).get("areaCentroid") if cw else None) or {}
check("1i clockwise outline: same positive area", near(acw.get("area"), 200, 1e-4), str(acw.get("area")))

gap = [[ox + 100, oy], [ox + 110, oy], [ox + 110, oy + 10], [ox + 100, oy + 10], [ox + 100, oy + 0.03]]
h_gap = result(edit("1j open outline whose ends are 0.03 apart", [{"op": "draw_polyline", "points": gap}])).get("handle")
ag = show("nearly closed", poly(h_gap).get("geometry", {}).get("areaCentroid") or {})
check("1k nearly closed outline gets an area", ag.get("area") is not None and near(ag.get("lastToFirst"), 0.03, 1e-6), str(ag))
h_open = result(edit("1l open line of three points", [{"op": "draw_polyline", "points": [[ox + 200, oy], [ox + 210, oy], [ox + 210, oy + 10]]}])).get("handle")
check("1m an open polyline has no area", poly(h_open).get("geometry", {}).get("areaCentroid") is None)

# ---------------------------------------------------------------- 2. vertical-geometry band rows re-added
bx, by = 40000.0, 40000.0
al = f"VG {tag}"
edit("2a fixture: alignment, profile and profile view", [
    {"op": "alignment_create", "name": al, "points": [[bx, by], [bx + 200, by], [bx + 400, by + 50]]},
    {"op": "profile_create", "alignment": al, "name": f"{al} FG", "pvis": [[0, 10], [150, 13], [300, 9], [400, 11]]},
    {"op": "profile_view_create", "alignment": al, "name": f"{al} PV", "at": [bx, by - 300]}])
sets = read("list_styles", quiet=True, kind="profile_view_band_set")
names = [s if isinstance(s, str) else s.get("name") for s in (sets.get("styles") if isinstance(sets, dict) else sets) or []]
vg_set = None
for nm in names:
    gs = read("get_style", quiet=True, kind="profile_view_band_set", name=nm)
    if "VerticalGeometry" in json.dumps(gs.get("bottom", []) + gs.get("top", [])):
        vg_set = nm
        break
print("band set with a vertical-geometry row:", vg_set, flush=True)
defn = read("get_style", kind="profile_view_band_set", name=vg_set) if vg_set else {}

if vg_set is None:
    check("2b a band set with a vertical-geometry row in this drawing (not testable without one)", False, str(names))
else:
    off = edit("2c import without re-adding", [{"op": "profile_view_bands", "profile_view": f"{al} PV", "band_set": vg_set,
                                                 "readd_vertical_geometry": False}])
    check("2d nothing re-added when turned off", result(off).get("verticalGeometryRowsReadded") == 0, str(result(off).get("verticalGeometryRowsReadded")))
    before = [b for b in result(off).get("bands", []) if b.get("type") == "VerticalGeometry"]
    on = edit("2e import with re-adding (default)", [{"op": "profile_view_bands", "profile_view": f"{al} PV", "band_set": vg_set}])
    n = result(on).get("verticalGeometryRowsReadded")
    after = [b for b in result(on).get("bands", []) if b.get("type") == "VerticalGeometry"]
    check("2f method is import", result(on).get("method") == "import", str(result(on).get("method")))
    has_vg = any(b.get("bandType") == "VerticalGeometry" for b in defn.get("top", []) + defn.get("bottom", []))
    check("2g rows from the first vertical-geometry row on re-added", ((n or 0) >= 1) if has_vg else (n == 0), str(n))
    # The first import on a view drops show-labels; a second import on the same view keeps what the view has.
    check("2g2 the band set's show-labels set back on imported rows", (result(off).get("labelsRestored") or 0) >= 1,
          f"first import {result(off).get('labelsRestored')}, second {result(on).get('labelsRestored')}")
    check("2h same number of vertical-geometry rows", len(after) == len(before), f"{len(before)} -> {len(after)}")
    order = lambda out: [(b.get("location"), b.get("type"), b.get("style")) for b in result(out).get("bands", [])]
    check("2h2 rows in the band set's order after re-adding", order(on) == order(off), json.dumps([order(off), order(on)]))
    check("2h3 no warning", not on.get("warnings"), json.dumps(on.get("warnings")))
    keys = ("style", "showLabels", "labelStart", "labelEnd")
    check("2i style and label settings kept", [{k: b.get(k) for k in keys} for b in after] == [{k: b.get(k) for k in keys} for b in before],
          json.dumps([[{k: b.get(k) for k in keys} for b in x] for x in (before, after)]))
    check("2j re-added rows read the profile", all(b.get("profile1") for b in after), json.dumps(after))
    # The band set's own rows, against the rows the import left in the view: shows whether the import drops ShowLabels.
    want = [b for b in defn.get("top", []) + defn.get("bottom", []) if b.get("bandType") == "VerticalGeometry"]
    print("vertical geometry in the band set:", json.dumps(want), flush=True)
    print("vertical geometry after import, before re-adding:", json.dumps(before), flush=True)
    check("2l the view's vertical-geometry rows show labels as the band set says",
          [b.get("showLabels") for b in after] == [b.get("showLabels") for b in want],
          f"{[b.get('showLabels') for b in after]} vs set {[b.get('showLabels') for b in want]}")
    # Rows listed one by one (no import): what a vertical-geometry row added with Add() shows.
    rows = edit("2m vertical-geometry row added one by one", [{"op": "profile_view_bands", "profile_view": f"{al} PV",
                "bottom": [{"type": "vertical_geometry", "style": (want[0].get("style") if want else "Geometry"), "profile1": f"{al} FG"}]}])
    print("one-by-one row:", json.dumps(result(rows).get("bands")), flush=True)
    check("2k no warning that a re-added row lost a setting",
          not any("lost" in w or "kept its style and profile, but not" in w for w in on.get("warnings", [])), json.dumps(on.get("warnings")))

print()
fails = [k for k, v in RESULTS.items() if v != "PASS"]
print(f"{len(RESULTS) - len(fails)} / {len(RESULTS)} PASS")
print("ALL PASS" if not fails else "FAILED: " + "; ".join(fails))
