"""Offline test of the tool description levels and MCP resources (roadmap #80): index (default), standard, compact,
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


os.environ.pop("C3D_MCP_STANDARD", None)
index = catalog.tool_description("all")
os.environ["C3D_MCP_STANDARD"] = "1"
standard = catalog.tool_description("all")
os.environ.pop("C3D_MCP_STANDARD")
os.environ["C3D_MCP_FULL"] = "1"
full = catalog.tool_description("all")
full_edit = catalog.tool_description("edit")
os.environ.pop("C3D_MCP_FULL")
os.environ["C3D_MCP_COMPACT"] = "1"
compact = catalog.tool_description("all")
os.environ.pop("C3D_MCP_COMPACT")

names = list(catalog.READ_ACTIONS) + list(catalog.EDIT_OPS) + list(catalog.LOCAL_ACTIONS)
# the default: an index (name, required parameters, '...' for optional ones); help gives the rest
check("default level is index", catalog.detail() == "index")
check("index is at most 40 % of standard", len(index) <= 0.40 * len(standard), f"{len(index)} vs {len(standard)}")
check("compact is smaller than index", len(compact) < len(index), f"{len(compact)}")
check("index lists every name", all(f"- {n}" in index for n in names),
      ", ".join(n for n in names if f"- {n}" not in index)[:200])
check("index keeps required parameters and marks optional ones", "- section_labels_add(alignment, group, ...)" in index)
check("index: an entry without parameters has no parentheses", "- list_surfaces\n" in index)
check("index carries no summaries", "- list_surfaces:" not in index and "Surfaces: name, type" not in index)
check("index tells the client to call help first", "call help with topic=<name>" in index and "Do not guess" in index
      and "topic=<[group title]>" in index)
check("index keeps the edit rules", "First call get_drawing_info" in index)
# the 0.26 - 0.28.1 default, still available with C3D_MCP_STANDARD=1
check("standard is at most 65 % of full", len(standard) <= 0.65 * len(full), f"{len(standard)} vs {len(full)}")
check("standard lists every name", all(f"- {n}" in standard for n in names),
      ", ".join(n for n in names if f"- {n}" not in standard)[:200])
check("standard keeps required parameters", "- section_labels_add(alignment, group, +" in standard)
check("standard tells the client to call help", "call help with topic=<name>" in standard)
check("full keeps every parameter description", "marker_style?" in full_edit and "comma-separated" not in full_edit.split("EDIT OPERATIONS")[1][:200])
split_edit = catalog.tool_description("edit")
check("split edit tool points to civil3d_read help", "civil3d_read help" in split_edit)
check("split import tool points to civil3d_read help", "civil3d_read help" in catalog.tool_description("import"))

# help is the only place a client learns a parameter since the index became the default: none may come back empty
undescribed = [f"{entry}.{key}" for entries in (catalog.READ_ACTIONS, catalog.LOCAL_ACTIONS, catalog.EDIT_OPS)
               for entry, (_, params) in entries.items() for key, text in params.items() if not str(text).strip()]
check("every parameter has a description", not undescribed, ", ".join(undescribed)[:300])
everything = {**catalog.READ_ACTIONS, **catalog.LOCAL_ACTIONS, **catalog.EDIT_OPS}
stray = [f"{entry}.{key}" for entry, row in catalog.PARAM_NOTES.items() for key in row
         if entry not in everything or key not in {k.rstrip("?") for k in everything[entry][1]}]
check("PARAM_NOTES names existing parameters only", not stray, ", ".join(stray))
check("a required layer or style has no default in its description",
      catalog.help_data("layer_set")["layer_set"]["params"]["name"] == "name of an existing layer")
check("an accessor's kind fills an empty description",
      catalog.help_data("layer_create")["layer_create"]["params"]["frozen?"] == "true or false")
check("a look-up names what must exist",
      catalog.help_data("get_profile_elevation")["get_profile_elevation"]["params"]["profile_name"]
      == "name of an existing profile of that alignment")

# help with a group title: what each entry of the group does (the index has no summaries)
group = catalog.help_data("[Pressure networks]")["[Pressure networks]"]
check("group help has the read actions and the edit operations of that title",
      "list_pressure_pipes" in group.get("readActions", {}) and "pressure_add" in group.get("editOperations", {}), str(list(group)))
check("group help gives summaries, not parameters", isinstance(group["readActions"]["list_pressure_pipes"], str))
check("group title without brackets, any case", "[terrain]" in catalog.help_data("terrain"))
check("group help hides edit operations from a read-only server",
      "editOperations" not in catalog.help_data("[Pressure networks]", include_edits=False)["[Pressure networks]"])
mixed = catalog.help_data("[Blocks], list_pipes")
check("group and name in one call", {"[Blocks]", "list_pipes"} <= set(mixed), str(list(mixed)))
try:
    catalog.help_data("no_such_topic")
    check("unknown topic names the groups", False)
except ValueError as exc:
    check("unknown topic names the groups", "[Gravity networks]" in str(exc), str(exc)[:120])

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
    encoded = json.loads((await mcp.read_resource("civil3d://help/%5BPressure%20networks%5D"))[0].content)
    check("help topic percent-decodes group titles", "[Pressure networks]" in encoded, str(list(encoded)))
    os.environ["C3D_MCP_SPLIT"] = "TRUE"
    try:
        split_upper = server.create_server()
        split_names = sorted(t.name for t in await split_upper.list_tools())
        check("C3D_MCP_SPLIT is case-insensitive", split_names == ["civil3d_edit", "civil3d_import", "civil3d_read"], str(split_names))
    finally:
        os.environ.pop("C3D_MCP_SPLIT", None)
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
print(f"description: index {len(index)} (default), standard {len(standard)}, compact {len(compact)}, full {len(full)} chars "
      f"(index is {100 * len(index) // len(standard)} % of standard)")
print("ALL OK" if not fails else f"{len(fails)} FAILED")
sys.exit(1 if fails else 0)
