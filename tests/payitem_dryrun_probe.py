"""Audit 0.28 L-7: are pay item changes undone by a dry run? Runs on the drawing left open by run_v028 (it has a
gravity network). Changes nothing on purpose: every edit here is a dry run. Output: tests\\results\\payitem_dryrun.txt"""
import glob
import json
import sys
import uuid
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "server"))
from bridge_client import EDIT_TIMEOUT, call  # noqa: E402

info = call("get_drawing_info", {})
if not info["name"].lower().startswith("drawing") or info["path"] != info["name"]:
    sys.exit("REFUSED: not an unsaved DrawingN test drawing")
target = info["target"]
pipes = call("list_pipes", {"target": target}).get("pipes", [])
if not pipes:
    sys.exit("REFUSED: no pipe in the drawing (run run_v028 first)")
h = pipes[0]["handle"]
csi = glob.glob(r"C:\ProgramData\Autodesk\C3D 2027\enu\Data\Pay Item Data\Getting Started\*.csv")
before = call("get_pay_items", {"handles": [h], "target": target})
print("before", json.dumps(before, default=str))
ops = [{"op": "pay_items_set", "handles": [h], "add": ["DRYRUN-1"]}]
if csi:
    ops.insert(0, {"op": "pay_items_set", "pay_item_file": {"path": csi[0], "format": "csv"}})
out = call("edit", {"operations": ops, "target": target, "request_id": str(uuid.uuid4()), "dry_run": True}, timeout=EDIT_TIMEOUT)
print("dry run", json.dumps({k: out.get(k) for k in ("applied", "dryRun", "error", "warnings")}, default=str))
after = call("get_pay_items", {"handles": [h], "target": target})
print("after", json.dumps(after, default=str))
items_ok = "DRYRUN-1" not in (after.get("objects") or [{}])[0].get("payItems", [])
file_ok = after.get("payItemFile") == before.get("payItemFile")
print(f"{'PASS' if items_ok else 'FAIL'}  pay item id added in a dry run is gone afterwards")
print(f"{'PASS' if file_ok else 'FAIL'}  pay item file opened in a dry run is not kept "
      f"(before {before.get('payItemFile')!r}, after {after.get('payItemFile')!r})")
