"""Live tests owed since 0.24 (run_v025_debt.bat): crossing_pressure_labels_add, split profile views via property_set,
and #18 the block attribute round trip (insert with values, attribute_set, read back).

Run it in the WaterGEMS test copy right after run_watergems.bat (it has profile views, a pressure network and blocks
with attributes), or in a *mcp_test* copy with those. Nothing is saved. Output: tests\\results\\v025_debt.txt
"""
import json
import sys
import uuid
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "server"))
from bridge_client import EDIT_TIMEOUT, call  # noqa: E402

RESULTS: dict[str, str] = {}
INFO = call("get_drawing_info")
TARGET = INFO["target"]
name = INFO["name"].lower()
if not (name.startswith("drawing") or "mcp_test" in name or "watergems import" in name):
    sys.exit(f"REFUSED: the active drawing is '{INFO['name']}'. Use the WaterGEMS test copy or a *mcp_test* copy.")
tag = uuid.uuid4().hex[:4]


def check(title, ok, detail=""):
    RESULTS[title] = "PASS" if ok else "FAIL"
    print(f"{RESULTS[title]:5} {title} {detail}", flush=True)


def show(title, out, cap=2500):
    text = json.dumps(out, indent=1, default=str)
    print(f"===== {title}\n{text if len(text) < cap else text[:cap] + chr(10) + '... (truncated)'}", flush=True)
    return out


def read(method, **params):
    return call(method, {**params, "target": TARGET})


def edit(title, ops):
    try:
        out = call("edit", {"operations": ops, "target": TARGET, "request_id": str(uuid.uuid4())}, timeout=EDIT_TIMEOUT)
    except Exception as exc:     # noqa: BLE001
        out = {"applied": False, "exception": str(exc)}
    return show("edit: " + title, out)


def result(out, i=0):
    try:
        return out["results"][i]["result"]
    except (KeyError, IndexError, TypeError):
        return {}


views = read("list_profile_views")["profileViews"]
nets = read("list_pressure_networks")["pressureNetworks"]


def crossings():
    if not views or not nets:
        check("crossing labels: fixture (profile view + pressure network)", False, f"{len(views)} views, {len(nets)} networks")
        return
    best = None
    for v in views:
        edit(f"show {nets[0]['name']} in {v['name']}", [{"op": "profile_view_add_parts", "profile_view": v["name"],
                                                         "pressure_network": nets[0]["name"]}])
        o = edit(f"crossing_pressure_labels_add on {v['name']}", [{"op": "crossing_pressure_labels_add", "profile_view": v["name"],
                                                                  "pressure_network": nets[0]["name"]}])
        if o.get("applied"):
            best = (v, o)
            if json.dumps(result(o)).count("handle") > 0:
                break
    check("crossing_pressure_labels_add applied", best is not None, "" if best else "refused on every view")
    if best:
        print("crossing result:", json.dumps(result(best[1]))[:600], flush=True)


def split():
    if not views:
        check("split profile view: fixture", False)
        return
    v = views[0]
    o = edit("property_set split_profile_view + split_height", [{"op": "property_set", "handle": v["handle"],
                                                               "properties": {"split_profile_view": True, "split_height": 25}}])
    r = result(o)
    check("property_set split_profile_view applied", o.get("applied") is True, str(o.get("error") or r)[:300])
    o = edit("property_set split_profile_view off", [{"op": "property_set", "handle": v["handle"], "properties": {"split_profile_view": False}}])
    check("property_set split_profile_view switched back off", o.get("applied") is True, str(o.get("error") or "")[:300])


def blocks_18():
    blocks = [b for b in read("list_blocks", limit=500)["blocks"] if b.get("hasAttributes")]
    show("blocks with attributes", blocks[:10], 1500)
    if not blocks:
        check("#18 fixture: a block with attributes in the drawing", False)
        return
    blk = blocks[0]["name"]
    # tags from an existing reference, else insert and read them
    o = edit(f"#18 insert {blk}", [{"op": "draw_block", "name": blk, "at": [0, 0, 0], "layer": "0"}])
    h = result(o).get("handle")
    check("#18 draw_block inserted", o.get("applied") is True and bool(h), str(o.get("error") or result(o))[:300])
    if not h:
        return
    props = show("block properties", read("get_block_properties", handle=h), 1500)
    tags = list((props.get("attributes") or {}).keys())
    check("#18 attributes read back", bool(tags), str(tags))
    if not tags:
        return
    values = {t: f"MCP-{tag}-{i}" for i, t in enumerate(tags)}
    o = edit("#18 attribute_set", [{"op": "attribute_set", "handle": h, "attributes": values}])
    check("#18 attribute_set applied", o.get("applied") is True, str(o.get("error") or "")[:300])
    after = read("get_block_properties", handle=h).get("attributes") or {}
    check("#18 values read back equal", all(after.get(t) == v for t, v in values.items()), str(after))
    o = edit("#18 insert with values", [{"op": "draw_block", "name": blk, "at": [10, 0, 0], "layer": "0",
                                          "attributes": {tags[0]: f"AT-INSERT-{tag}"}}])
    h2 = result(o).get("handle")
    got = (read("get_block_properties", handle=h2).get("attributes") or {}) if h2 else {}
    check("#18 value given at insertion read back", got.get(tags[0]) == f"AT-INSERT-{tag}", str(got))
    edit("#18 clean up the two inserts", [{"op": "entity_erase", "handles": [x for x in (h, h2) if x]}])


for fn in (crossings, split, blocks_18):
    try:
        fn()
    except Exception as exc:     # noqa: BLE001
        check(f"{fn.__name__} ran without a test-script error", False, f"{type(exc).__name__}: {exc}")

print()
fails = [k for k, v in RESULTS.items() if v != "PASS"]
print(f"{len(RESULTS) - len(fails)} / {len(RESULTS)} PASS")
print("ALL PASS" if not fails else "FAILED: " + "; ".join(fails))
