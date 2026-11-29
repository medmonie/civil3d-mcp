"""Live test of 0.25 on the WaterGEMS sample (run_v025_water.bat), after run_watergems.bat built the network in the
copy 'PL15-21-WYTE-WTR-PLN - WaterGEMS import.dwg' (still the active drawing): import tags (0.24, never live-tested),
objectDescription on pressure parts, and model_compare model: watergems. Nothing is saved.
Output: tests\\results\\v025_water.txt
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "server"))
import model_compare  # noqa: E402
from bridge_client import call  # noqa: E402

WATER = Path(__file__).resolve().parents[2] / "water network"
SRC = {"model": "watergems", "path": str(WATER / "Output from water model.xlsx")}
RESULTS: dict[str, str] = {}


def check(title, ok, detail=""):
    RESULTS[title] = "PASS" if ok else "FAIL"
    print(f"{RESULTS[title]:5} {title} {detail}", flush=True)


def show(title, out, cap=4000):
    text = json.dumps(out, indent=1, default=str)
    print(f"===== {title}\n{text if len(text) < cap else text[:cap] + chr(10) + '... (truncated)'}", flush=True)
    return out


info = call("get_drawing_info")
if "watergems import" not in info["name"].lower():
    sys.exit(f"REFUSED: the active drawing is '{info['name']}'. Run run_watergems.bat first (it makes the test copy).")
TARGET = info["target"]
nets = call("list_pressure_networks", {"target": TARGET}).get("pressureNetworks", [])
show("pressure networks", nets, 1500)
NET = nets[0]["name"] if nets else "Water"

try:
    pipes = call("list_pressure_pipes", {"network_name": NET, "limit": 5000, "target": TARGET})["pipes"]
    tags = call("get_source_tags", {"handles": [p["handle"] for p in pipes], "source": "WaterGEMS", "limit": 20000, "target": TARGET})
    tagged = len(tags.get("objects", []))
    check("WaterGEMS import tagged its pipes (0.24)", tagged > 0 and tagged >= 0.9 * len(pipes), f"{tagged} of {len(pipes)}")
    desc = [p.get("objectDescription") for p in pipes]
    check("list_pressure_pipes reports objectDescription", any(isinstance(d, str) and "Ø" in d for d in desc), str(desc[:3]))
    apps = call("list_pressure_appurtenances", {"network_name": NET, "limit": 5000, "target": TARGET})["appurtenances"]
    check("appurtenances report objectDescription key", all("objectDescription" in a for a in apps), str(len(apps)))
except Exception as exc:     # noqa: BLE001
    check("tags / descriptions ran without a test-script error", False, f"{type(exc).__name__}: {exc}")

try:
    out = show("model_compare watergems", model_compare.compare({**SRC, "network": NET, "target": TARGET}), 15000)
    m = out.get("matched", {})
    check("model_compare watergems ran and matched by tag", m.get("byTag", 0) > 0, str(m))
    check("fresh import: no pipe only in the model", not [r for r in out.get("onlyInModel", []) if r["kind"] == "pipe"],
          str(out.get("onlyInModel", [])[:5]))
    print("differencesByField (facts, not failures):", json.dumps(out.get("differencesByField")), flush=True)
except Exception as exc:     # noqa: BLE001
    check("model_compare ran without a test-script error", False, f"{type(exc).__name__}: {exc}")

print()
fails = [k for k, v in RESULTS.items() if v != "PASS"]
print(f"{len(RESULTS) - len(fails)} / {len(RESULTS)} PASS")
print("ALL PASS" if not fails else "FAILED: " + "; ".join(fails))
