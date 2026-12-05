"""Live test of 0.28.2 (run_index_live.bat): the real stdio MCP server (server/server.py) against the running Civil 3D.

Checks what a client sees: the index description, help by group title, compact replies, refused unknown parameter
names (0.28.1) and an edit through the server as a dry run. Run it in a NEW unsaved DrawingN after MCPALLOW; every edit
here is a dry run, so the drawing is not changed. Output: tests\\results\\index_live.txt
"""
import asyncio
import json
import sys
import uuid
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

ROOT = Path(__file__).resolve().parent.parent
RESULTS: dict[str, str] = {}


def check(title, ok, detail=""):
    RESULTS[title] = "PASS" if ok else "FAIL"
    print(f"{RESULTS[title]:5} {title} {str(detail)[:300]}", flush=True)


def text_of(result) -> str:
    return "".join(getattr(c, "text", "") for c in result.content)


async def main() -> None:
    server = StdioServerParameters(command=sys.executable, args=["-B", str(ROOT / "server" / "server.py")])
    async with stdio_client(server) as (read, write):
        async with ClientSession(read, write) as session:
            init = await session.initialize()
            check("serverInfo.version is the release", init.serverInfo.version == "0.28.2", init.serverInfo.version)

            tools = (await session.list_tools()).tools
            civil = next((t for t in tools if t.name == "civil3d"), None)
            desc = civil.description if civil else ""
            size = len(desc.encode("utf-8"))
            check("one civil3d tool", civil is not None, [t.name for t in tools])
            check("description is the index (under 16 KB)", 0 < size < 16_000, f"{size} bytes")
            check("description says to call help first", "Do not guess a parameter's name" in desc)
            check("index entry form: required parameters and '...'", "- corridor_transitions_set(corridor, ...)" in desc,
                  next((l for l in desc.splitlines() if "corridor_transitions_set" in l), ""))

            async def call(action, params=None):
                r = await session.call_tool("civil3d", {"action": action, "params": params or {}})
                return r, text_of(r)

            r, t = await call("help", {"topic": "[Corridors]"})
            data = json.loads(t) if not r.isError else {}
            group = data.get("[Corridors]", {})
            check("help by group title gives reads and edits of the group",
                  "get_corridor_transitions" in group.get("readActions", {}) and "corridor_transitions_set" in group.get("editOperations", {}),
                  t[:200])
            r, t = await call("help", {"topic": "Pressure networks, pressure_add"})
            check("help mixes a title and a name", not r.isError and "pressure_add" in t and "[Pressure networks]" in t, t[:200])
            r, t = await call("help", {"topic": "no such thing"})
            check("unknown help topic lists the group titles", r.isError and "[Corridors]" in t, t[:200])

            r, t = await call("get_drawing_info")
            info = json.loads(t) if not r.isError else {}
            name = info.get("name", "")
            if not (name.lower().startswith("drawing") and info.get("path") == name and info.get("editingAllowed")):
                check("scratch drawing (unsaved DrawingN with MCPALLOW)", False, t[:200])
                return
            check("reply is compact JSON (no indentation)", "\n " not in t and t.startswith("{"), t[:80])
            target = info["target"]

            r, t = await call("list_layers", {"bogus": 1})
            check("unknown read parameter refused", r.isError and "bogus" in t, t[:200])
            ops = [{"op": "layer_create", "name": f"MCP-INDEX-{uuid.uuid4().hex[:4]}", "colour": 1}]
            r, t = await call("edit", {"operations": ops, "target": target, "request_id": str(uuid.uuid4()), "dry_run": True})
            check("unknown operation parameter refused with the nearest name", r.isError and "color" in t, t[:200])
            ops[0]["color"] = 1
            del ops[0]["colour"]
            r, t = await call("edit", {"operations": ops, "target": target, "request_id": str(uuid.uuid4()), "dry_run": True})
            out = json.loads(t) if not r.isError else {}
            check("edit through the server (dry run)", out.get("dryRun") is True, t[:300])
            r, t = await call("list_layers")
            check("dry run left no layer", ops[0]["name"] not in t, ops[0]["name"])

    passed = sum(v == "PASS" for v in RESULTS.values())
    failed = [k for k, v in RESULTS.items() if v == "FAIL"]
    print(f"\n{passed} / {len(RESULTS)} passed" + (f"; FAILED: {failed}" if failed else "; ALL PASS"), flush=True)


asyncio.run(main())
