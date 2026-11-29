"""Live test of roadmap #18 (run_v025_blocks.bat): block attribute round trip with a real title block.

The title block is read from ..\\Drawing with title block attribute\\*.dwg WITHOUT opening that drawing (inspect_file,
then block_import copies only that block definition). Then: insert with values, read back, attribute_set, read back.
Run it in a NEW unsaved drawing (DrawingN, after MCPALLOW). Nothing is saved. Output: tests\\results\\v025_blocks.txt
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
if not (INFO["name"].lower().startswith("drawing") or "mcp_test" in INFO["name"].lower()):
    sys.exit(f"REFUSED: the active drawing is '{INFO['name']}'. Run this in a new unsaved drawing (DrawingN).")
FOLDER = Path(__file__).resolve().parents[2] / "Drawing with title block attribute"
tag = uuid.uuid4().hex[:4]


def check(title, ok, detail=""):
    RESULTS[title] = "PASS" if ok else "FAIL"
    print(f"{RESULTS[title]:5} {title} {detail}", flush=True)


def show(title, out, cap=3000):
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
    return show("edit: " + title, out, 1500)


def result(out, i=0):
    try:
        return out["results"][i]["result"]
    except (KeyError, IndexError, TypeError):
        return {}


def blocks_18():
    files = sorted(FOLDER.glob("*.dwg"))
    check("fixture: a drawing in 'Drawing with title block attribute'", bool(files), str(FOLDER))
    if not files:
        return
    src = str(files[0])
    info = read("inspect_file", path=src, limit=2000)
    blocks = [b for b in info.get("blocks", []) if b.get("attributes")]
    show("blocks with attributes in the source drawing (not opened)",
         [{"name": b["name"], "attributes": [a["tag"] for a in b["attributes"]], "references": b.get("references")} for b in blocks])
    check("#18 inspect_file finds attributed blocks", bool(blocks), str(info.get("error") or ""))
    if not blocks:
        return
    blk = max(blocks, key=lambda b: (b.get("references") or 0, len(b["attributes"])))["name"]
    o = edit(f"#18 block_import '{blk}'", [{"op": "block_import", "path": src, "blocks": [blk]}])
    check("#18 block_import copied the title block", o.get("applied") is True, str(o.get("error") or result(o))[:300])
    if not o.get("applied"):
        return
    o = edit(f"#18 insert '{blk}'", [{"op": "draw_block", "name": blk, "at": [0, 0, 0], "layer": "0"}])
    h = result(o).get("handle")
    check("#18 draw_block inserted", o.get("applied") is True and bool(h), str(o.get("error") or result(o))[:300])
    if not h:
        return
    props = show("block properties after insert", read("get_block_properties", handle=h), 2000)
    tags = list((props.get("attributes") or {}).keys())
    check("#18 attributes read back", bool(tags), str(tags))
    if not tags:
        return
    values = {t: f"MCP-{tag}-{i}" for i, t in enumerate(tags)}
    o = edit("#18 attribute_set (every attribute)", [{"op": "attribute_set", "handle": h, "attributes": values}])
    check("#18 attribute_set applied", o.get("applied") is True, str(o.get("error") or "")[:300])
    after = read("get_block_properties", handle=h).get("attributes") or {}
    wrong = {t: after.get(t) for t, v in values.items() if after.get(t) != v}
    check("#18 every value read back equal", not wrong, str(wrong)[:300])
    o = edit("#18 insert with a value", [{"op": "draw_block", "name": blk, "at": [5000, 0, 0], "layer": "0",
                                           "attributes": {tags[0]: f"AT-INSERT-{tag}"}}])
    h2 = result(o).get("handle")
    got = (read("get_block_properties", handle=h2).get("attributes") or {}) if h2 else {}
    check("#18 value given at insertion read back", got.get(tags[0]) == f"AT-INSERT-{tag}", str(got)[:300])
    o = edit("#18 unknown tag refused", [{"op": "attribute_set", "handle": h, "attributes": {f"NO_SUCH_TAG_{tag}": "x"}}])
    check("#18 unknown tag refused (nothing changed)", o.get("applied") is False, str(o.get("error"))[:200])


try:
    blocks_18()
except Exception as exc:     # noqa: BLE001
    check("blocks_18 ran without a test-script error", False, f"{type(exc).__name__}: {exc}")

print()
fails = [k for k, v in RESULTS.items() if v != "PASS"]
print(f"{len(RESULTS) - len(fails)} / {len(RESULTS)} PASS")
print("ALL PASS" if not fails else "FAILED: " + "; ".join(fails))
