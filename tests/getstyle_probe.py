"""Find the style kind whose get_style stops Civil 3D: logs each call before making it. Read-only. Output:
tests\\results\\getstyle_probe.txt (the last 'BEGIN' line without an 'OK' after it is the culprit)."""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "server"))
import catalog  # noqa: E402
from bridge_client import call  # noqa: E402

start = sys.argv[1] if len(sys.argv) > 1 else None
SKIP: set[str] = set()   # kinds to leave out (assembly and intersection crashed before the 6 Dec fix)
kinds = [k.strip() for k in catalog.STYLE_KINDS.split("|")]
if start:
    kinds = kinds[kinds.index(start):]
target = call("get_drawing_info", {})["target"]
for kind in kinds:
    if kind in SKIP:
        continue
    try:
        names = [s.get("name") for s in call("list_styles", {"kind": kind, "target": target}).get("styles", [])]
    except Exception as exc:   # noqa: BLE001
        print(f"LISTFAIL {kind}: {exc}", flush=True)
        continue
    if not names:
        continue
    print(f"BEGIN {kind} '{names[0]}'", flush=True)
    try:
        g = call("get_style", {"kind": kind, "name": names[0], "target": target})
        print(f"OK    {kind} ({len(str(g))} chars)", flush=True)
    except Exception as exc:   # noqa: BLE001
        print(f"ERR   {kind}: {str(exc)[:200]}", flush=True)
print("DONE", flush=True)
