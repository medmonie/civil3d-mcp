"""Offline test of the v0.26 tool description levels and MCP resources (roadmap #80): standard (default), compact,
full; civil3d://help, civil3d://help/{topic}, civil3d://drawing (Civil 3D not needed: an unreachable bridge is reported)."""
import asyncio
import json
import os
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "server"))
os.environ.pop("C3D_MCP_COMPACT", None)
os.environ.pop("C3D_MCP_FULL", None)
os.environ.pop("C3D_MCP_SPLIT", None)
os.environ["C3D_BRIDGE_FILE"] = str(Path(__file__).resolve().parent / "no-such-bridge.json")   # drawing resource must report, not hang
import catalog  # noqa: E402
import server  # noqa: E402

fails = []


def check(name, ok, detail=""):
    print(("PASS " if ok else "FAIL ") + name + (f"  ({detail})" if detail else ""))
    if not ok:
        fails.append(name)


standard = catalog.tool_description("all")
os.environ["C3D_MCP_FULL"] = "1"
full = catalog.tool_description("all")
full_edit = catalog.tool_description("edit")
os.environ.pop("C3D_MCP_FULL")
os.environ["C3D_MCP_COMPACT"] = "1"
compact = catalog.tool_description("all")
os.environ.pop("C3D_MCP_COMPACT")

check("default level is standard", catalog.detail() == "standard")
check("standard is at most 65 % of full", len(standard) <= 0.65 * len(full), f"{len(standard)} vs {len(full)}")
check("compact is smaller than standard", len(compact) < len(standard), f"{len(compact)}")
names = list(catalog.READ_ACTIONS) + list(catalog.EDIT_OPS) + list(catalog.LOCAL_ACTIONS)
check("standard lists every name", all(f"- {n}" in standard for n in names),
      ", ".join(n for n in names if f"- {n}" not in standard)[:200])
check("standard keeps required parameters", "- section_labels_add(alignment, group, +" in standard)
check("standard tells the client to call help", "call help with topic=<name>" in standard)
check("full keeps every parameter description", "marker_style?" in full_edit and "comma-separated" not in full_edit.split("EDIT OPERATIONS")[1][:200])
split_edit = catalog.tool_description("edit")
check("split edit tool points to civil3d_read help", "civil3d_read help" in split_edit)
check("split import tool points to civil3d_read help", "civil3d_read help" in catalog.tool_description("import"))

mcp = server.create_server()
ro = server.create_server(read_only=True)


async def resources():
    listed = [str(r.uri) for r in await mcp.list_resources()]
    templates = [t.uriTemplate for t in await mcp.list_resource_templates()]
    check("resources listed", {"civil3d://help", "civil3d://drawing"} <= set(listed), str(listed))
    check("help topic template listed", "civil3d://help/{topic}" in templates, str(templates))
    idx = json.loads((await mcp.read_resource("civil3d://help"))[0].content)
    check("help index has edit operations", "editOperations" in idx and any("section_labels_add" in v for v in idx["editOperations"].values()))
    one = json.loads((await mcp.read_resource("civil3d://help/section_labels_add"))[0].content)
    check("help topic gives params", "network?" in one["section_labels_add"]["params"])
    two = json.loads((await mcp.read_resource("civil3d://help/profile_labels_add,sheet_index_table"))[0].content)
    check("help topic takes several names", set(two) == {"profile_labels_add", "sheet_index_table"})
    ro_idx = json.loads((await ro.read_resource("civil3d://help"))[0].content)
    check("read-only index hides edits", "editOperations" not in ro_idx)
    try:
        await ro.read_resource("civil3d://help/section_labels_add")
        check("read-only help hides edit ops", False)
    except Exception:
        check("read-only help hides edit ops", True)
    drawing = json.loads((await mcp.read_resource("civil3d://drawing"))[0].content)
    check("drawing resource reports an unreachable bridge", "unreachable" in drawing or "path" in drawing, str(drawing)[:120])


asyncio.run(resources())
print(f"description: standard {len(standard)}, compact {len(compact)}, full {len(full)} chars "
      f"({100 * len(standard) // len(full)} % / {100 * len(compact) // len(full)} % of full)")
print("ALL OK" if not fails else f"{len(fails)} FAILED")
sys.exit(1 if fails else 0)
