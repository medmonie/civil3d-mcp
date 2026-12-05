"""Probe for 0.28: pay items on a corridor feature-line code, with Civil 3D's shipped CSI pay item file open.
Runs on the drawing left open by run_v028 (it has corridor 'COR <tag>'); changes only that unsaved test drawing."""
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
cors = [c["name"] for c in call("list_corridors", {"target": target}).get("corridors", []) if c["name"].startswith("COR ")]
pay = glob.glob(r"C:\ProgramData\Autodesk\C3D 2027\enu\Data\Pay Item Data\CSI\*.csv")[0]
first = Path(pay).read_text(encoding="utf-8").splitlines()[1].split(",")[0]
print("corridor", cors, "id", repr(first))
out = call("edit", {"operations": [{"op": "pay_items_set", "pay_item_file": {"path": pay, "format": "csv"},
                                    "corridor_codes": [{"corridor": cors[0], "code": "ETW", "pay_items": [first]}]}],
                    "target": target, "request_id": str(uuid.uuid4())}, timeout=EDIT_TIMEOUT)
print(json.dumps(out, indent=1, default=str)[:1500])
codes = call("get_corridor_codes", {"corridor": cors[0], "target": target})
print([f for f in codes.get("featureLineCodes", []) if f.get("code") == "ETW"])
