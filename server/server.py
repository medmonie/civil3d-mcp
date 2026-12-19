"""Civil 3D MCP server (stdio). An MCP client launches this process; it forwards calls to the C3dMcpBridge plugin
running inside Civil 3D (see bridge_client.py).

The default `civil3d(action, params)` tool reads and edits. Edits require permission inside Civil 3D.
Pass --read-only to expose only `civil3d_read`.

Set C3D_MCP_SPLIT=1 to expose separate read and edit tools in a regular session.
--configure-clients [exe] / --remove-clients add or remove civil3d in Claude Desktop, Codex, and Gemini (install.bat).
--run-chatgpt-tunnel starts OpenAI's tunnel-client with this server, read-only (ChatGPT in a browser).
"""
from __future__ import annotations

import argparse
import functools
import json
import os
import sys
import urllib.parse
from threading import Event
from typing import Any, Callable

import anyio
from mcp.server.fastmcp import Context, FastMCP
from mcp.types import CallToolResult, ImageContent, TextContent, ToolAnnotations
from pydantic import StrictBool

import catalog
import filepolicy
import model_compare
import qa
import sewergems
import watergems
import sheets
from bridge_client import EDIT_TIMEOUT, MAX_OPERATIONS, BridgeError, DrawingTarget, call, request_cancelled

def _help(params: dict[str, Any], *, include_edits: bool) -> dict[str, Any]:
    topic = params.get("topic")
    if topic is not None and not isinstance(topic, str):
        raise ValueError("help topic must be a string.")
    data = catalog.help_data(topic, include_edits=include_edits)
    if topic is not None:
        return data
    # Report version drift between the running plugin and this catalogue.
    try:
        live = call("list_actions")
        plugin_actions = {a["name"] for a in live["actions"]}
        plugin_ops = set(live.get("editOperations", []))
        data["plugin"] = {
            "bridgeVersion": live.get("bridgeVersion"),
            "editPermission": live.get("editPermission"),
            "missingInPlugin": sorted((set(catalog.READ_ACTIONS) | {"edit"}) - plugin_actions)
                               + sorted(f"edit:{o}" for o in set(catalog.EDIT_OPS) - plugin_ops),
            "undocumentedInCatalogue": sorted(plugin_actions - set(catalog.READ_ACTIONS) - {"edit"})
                                       + sorted(f"edit:{o}" for o in plugin_ops - set(catalog.EDIT_OPS)),
        }
    except BridgeError as exc:
        data["plugin"] = {"unreachable": str(exc)}
    except (KeyError, TypeError) as exc:
        data["plugin"] = {"unreachable": f"the add-in's list_actions reply is not in the expected form ({exc!r}); update the add-in"}
    return data


def _write_result(action: str, result: dict[str, Any]) -> dict[str, Any] | CallToolResult:
    """Preserve the CAD receipt when a drawing operation reports failure."""
    if action == "edit":
        failed = (result.get("afterCommitSucceeded") is False or result.get("state") == "error"
                  or bool(result.get("error")) or "failedAt" in result or result.get("permission") == "not granted"
                  or (result.get("applied") is False and result.get("dryRun") is not True))
    else:
        core = result.get("core") or {}
        finish = result.get("finish") or {}
        after_commit_failed = (core.get("afterCommitSucceeded") is False
                               or finish.get("afterCommitSucceeded") is False)
        successful_dry_run = (result.get("dryRun") is True and core.get("dryRun") is True
                              and "failedAt" not in core and not core.get("error")
                              and core.get("state") != "error"
                              and core.get("permission") != "not granted")
        failed = after_commit_failed or (result.get("built") is False and result.get("pending") is not True and not successful_dry_run)
    if not failed:
        return result
    return CallToolResult(isError=True, structuredContent=result, content=[TextContent(type="text", text=_text(result))])


def _text(value: Any) -> str:
    """Compact JSON. FastMCP would write a dict with a 2-space indent: 1.7 times the size for a layer list, 2.3 times
    for a coordinate list, all of it paid for in the client's context."""
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"))


def _image_reply(result: Any) -> Any:
    """view_snapshot: the PNG as an MCP image the client can look at, with the rest of the reply as text beside it."""
    image = result.get("image") if isinstance(result, dict) else None
    if not isinstance(image, dict) or not isinstance(image.get("data"), str):
        return result
    meta = {k: v for k, v in result.items() if k != "image"}
    return CallToolResult(content=[ImageContent(type="image", data=image["data"], mimeType=image.get("mimeType") or "image/png"),
                                   TextContent(type="text", text=_text(meta))])


def _reply(value: Any) -> Any:
    """What a tool returns: a failure receipt as it is, anything else as compact JSON text."""
    return value if isinstance(value, CallToolResult) else _text(value)


# Parameters that name a file or folder on this PC, in any action or edit operation.
# tests/policy_test.py compares this with every NeedFullPath(...) name in the plugin sources.
FILE_PARAMS = frozenset({"path", "file", "folder", "template", "manholes_csv", "outfalls_csv", "conduits_csv", "rename_csv",
                         "import_csv", "export_csv", "categorization", "stylesheet", "csv"})
_remote = False   # set by --remote: the client is not on this PC (ChatGPT through the tunnel)


MAX_FILE_PARAM_DEPTH = 8


def _file_params(value: Any, depth: int = 0) -> list[str]:
    """Names of the file parameters a request carries (also inside edit operations)."""
    if depth > MAX_FILE_PARAM_DEPTH:
        raise ValueError("Request parameters are nested too deeply for remote file-policy inspection.")
    if isinstance(value, dict):
        found = [k for k, v in value.items() if k in FILE_PARAMS and isinstance(v, str) and v.strip()]
        for v in value.values():
            if isinstance(v, (dict, list)):
                found += _file_params(v, depth + 1)
        return found
    if isinstance(value, list):
        found = []
        for item in value:
            if isinstance(item, (dict, list)):
                found += _file_params(item, depth + 1)
        return found
    return []


def _remote_file_guard(name: str, params: dict[str, Any], *, remote: bool | None = None) -> None:
    """A remote client may name files only inside the folders this PC allows (policy.json).

    A client on this PC acts as its user. A cloud chat does not: without a boundary it could ask for any drawing or
    workbook the Windows user can open (inspect_file, list_entities path, the import checks) and take the content away.
    The open drawing stays readable; the plugin and filepolicy.py enforce the folders once the policy exists.
    """
    if not (_remote if remote is None else remote):
        return
    named = sorted(set(_file_params(params)))
    if named and filepolicy.allowed_roots() is None:
        raise ValueError(
            f"{name}: reading files by path ({', '.join(named)}) is off for a remote client until this PC limits MCP file "
            f"access to project folders. Create {filepolicy.policy_file()} with "
            '{"allowedRoots": ["D:\\\\Projects"]}. The drawing open in Civil 3D can be read without it.')


# Actions computed by this server: name -> (handler taking params, needs a write-enabled tool).
MAX_BATCH_READS = 20


def _read_batch(params: dict[str, Any]) -> dict[str, Any]:
    """read_batch (0.33): several read actions in one tool call, so a task's opening reads cost one round trip."""
    reads = params.get("reads")
    if not isinstance(reads, list) or not reads:
        raise ValueError("read_batch needs reads: a non-empty list of {action, params?}.")
    if len(reads) > MAX_BATCH_READS:
        raise ValueError(f"read_batch: {len(reads)} reads; the limit is {MAX_BATCH_READS} per call.")
    stop = params.get("stop_on_error", False)
    if type(stop) is not bool:
        raise ValueError("read_batch: stop_on_error must be true or false.")
    target = params.get("target")
    results: list[dict[str, Any]] = []
    for index, item in enumerate(reads, 1):
        if not isinstance(item, dict) or not isinstance(item.get("action"), str):
            raise ValueError(f"read_batch: item {index} must be {{action, params?}}.")
        unknown = sorted(set(item) - {"action", "params"})
        if unknown:
            raise ValueError(f"read_batch: item {index} has unknown key(s) {', '.join(unknown)}; use {{action, params?}}.")
        name = item["action"].strip()
        if name not in catalog.READ_ACTIONS or name == "view_snapshot":
            raise ValueError(f"read_batch: item {index} '{name}' is not a read action that can be batched "
                             "(edits, imports, help, checks and view_snapshot run on their own).")
        sub = item.get("params") or {}
        if not isinstance(sub, dict):
            raise ValueError(f"read_batch: item {index} params must be an object.")
        if target is not None and "target" not in sub:
            sub = {**sub, "target": target}
        try:
            results.append({"index": index, "action": name, "ok": True,
                            "result": _dispatch(name, sub, True, False, include_edit_help=False)})
        except Exception as exc:  # noqa: BLE001 - every failure is reported in place, like a single read would
            results.append({"index": index, "action": name, "ok": False, "error": str(exc)})
            if stop:
                break
    return {"count": len(results), "failed": sum(1 for r in results if not r["ok"]), "results": results}


def _local_handlers() -> dict[str, tuple[Callable[[dict[str, Any]], Any], bool]]:
    return {
        "read_batch": (_read_batch, False),
        "sewergems_import": (sewergems.build, True),
        "watergems_import": (watergems.build, True),
        "pp_sheets_create": (sheets.build, True),
        "band_table_refresh": (sewergems.band_refresh, True),
        "check_layer_names": (_check_layer_names, False),
        "check_default_names": (lambda params: qa.check_default_names(params.get("target")), False),
        "qa_checks": (qa.qa_checks, False),
        "model_compare": (model_compare.compare, False),
        "sewergems_check": (sewergems.check, False),
        "watergems_check": (watergems.check, False),
        "pp_sheets_plan": (sheets.check, False),
    }


# A check is usually sent the same parameters as its import, so each family accepts the names of all its members.
_FAMILIES = (("sewergems_check", "sewergems_import", "band_table_refresh"), ("watergems_check", "watergems_import"),
             ("pp_sheets_plan", "pp_sheets_create"))


def _local_params(name: str) -> frozenset[str]:
    family = next((f for f in _FAMILIES if name in f), (name,))
    accepted: set[str] = {"target"}
    for member in family:
        accepted |= catalog.accepted_params(member)
    module = {"sewergems": sewergems, "watergems": watergems}.get(name.split("_")[0])
    accepted |= set(getattr(module, "DEFAULTS", {}))        # options the import reads with a default
    return frozenset(accepted)


def _env_flag(name: str) -> bool:
    return os.environ.get(name, "").strip().lower() in ("1", "true", "yes")


def _lenient() -> bool:
    """C3D_MCP_LENIENT=1: unknown parameter names are ignored again, as up to 0.28.0."""
    return _env_flag("C3D_MCP_LENIENT")


def _known_params(what: str, given: dict[str, Any], accepted: frozenset[str]) -> None:
    if _lenient():
        return
    refusal = catalog.unknown_params(what, given, accepted)
    if refusal:
        raise ValueError(refusal)


def _check_layer_names(params: dict[str, Any]) -> Any:
    pattern = params.get("pattern")
    skip_xrefs = params.get("skip_xref_layers", True)
    if not isinstance(pattern, str):
        raise ValueError("check_layer_names needs params.pattern as a string.")
    if type(skip_xrefs) is not bool:
        raise ValueError("skip_xref_layers must be true or false.")
    return qa.check_layer_names(pattern, skip_xrefs, params.get("target"))


def _dispatch(action: str, params: dict[str, Any] | None, allow_read: bool, allow_edit: bool,
              *, include_edit_help: bool = True, remote: bool | None = None) -> Any:
    if params is None:
        params = {}
    if not isinstance(params, dict):
        raise ValueError("params must be an object, e.g. {\"network_name\": \"W-01\"}.")
    name = (action or "").strip()
    _remote_file_guard(name, params, remote=remote)

    if name == "edit":
        if not allow_edit:
            raise ValueError("This tool only reads. Use a write-enabled Civil 3D tool to change the drawing.")
        _known_params("edit", params, catalog.EDIT_ACTION_PARAMS)
        if type(params.get("dry_run", False)) is not bool:
            raise ValueError("dry_run must be true or false.")
        ops = params.get("operations")
        if not isinstance(ops, list) or not ops:
            raise ValueError("edit needs params.operations: a non-empty list of {op: ..., ...}. See action='help', topic='edit'.")
        if len(ops) > MAX_OPERATIONS:
            raise ValueError(f"edit: {len(ops)} operations; the limit is {MAX_OPERATIONS} per call. Send several edits.")
        if not all(isinstance(o, dict) for o in ops):
            raise ValueError("Every item of params.operations must be an object {op: ..., ...}.")
        unknown = sorted({str(o.get("op")) for o in ops} - set(catalog.EDIT_OPS))
        if unknown:
            raise ValueError(f"Unknown edit operation(s): {', '.join(unknown)}. Available: {', '.join(catalog.EDIT_OPS)}")
        for index, op in enumerate(ops, 1):
            _known_params(f"operation {index} ({op['op']})", {k: v for k, v in op.items() if k != "op"},
                          catalog.accepted_params(op["op"]))
        return _write_result(name, call("edit", params, timeout=EDIT_TIMEOUT))

    local = _local_handlers().get(name)
    if local is not None and local[1]:
        if not allow_edit:
            raise ValueError(f"{name} needs a write-enabled tool: civil3d, or civil3d_import in split mode.")
        _known_params(name, params, _local_params(name))
        return _write_result(name, local[0](params))

    if not allow_read:
        raise ValueError("This tool only edits (action='edit'). Use the civil3d_read tool for everything else.")
    if name == "help":
        _known_params(name, params, catalog.accepted_params(name))
        return _help(params, include_edits=include_edit_help)
    if local is not None:
        _known_params(name, params, _local_params(name))
        return local[0](params)
    if name in catalog.READ_ACTIONS:
        _known_params(name, params, catalog.accepted_params(name))
        if name == "view_snapshot":
            return _image_reply(call(name, params, timeout=EDIT_TIMEOUT))
        return call(name, params)
    if name in catalog.EDIT_OPS:
        raise ValueError(f"'{name}' is an edit operation: call action='edit' with params={{\"operations\": [{{\"op\": \"{name}\", ...}}]}}.")
    raise ValueError(f"Unknown action '{name}'. Use action='help' for the list.")


HEARTBEAT_SECONDS = 10.0


async def _off_loop(ctx: Context | None, work: Callable[[], Any]) -> Any:
    """Run a blocking bridge call (socket I/O for up to EDIT_TIMEOUT) in a worker thread.

    FastMCP awaits async tools but calls sync tools directly on the event loop, so a sync tool that blocks for minutes
    freezes the whole stdio session: no pings, no notifications/cancelled, no other requests. While the call runs, a
    progress notification is sent every HEARTBEAT_SECONDS when the client supplied a progressToken, so clients that
    reset their request timeout on progress keep waiting for the permission dialog or a long import.
    The worker stays attached until the active bridge request returns. A cancellation signal stops it from sending
    subsequent bridge requests, and an edit already sent to Civil 3D keeps its request identity.
    """
    stop = Event()

    async def watch_cancellation() -> None:
        try:
            await anyio.sleep_forever()
        finally:
            stop.set()

    async def heartbeat(context: Context) -> None:
        beats = 0
        while True:
            await anyio.sleep(HEARTBEAT_SECONDS)
            beats += 1
            try:
                await context.report_progress(beats, None, "Waiting for Civil 3D")
            except Exception:  # Progress is best effort.
                return

    token = request_cancelled.set(stop)
    try:
        async with anyio.create_task_group() as tg:
            tg.start_soon(watch_cancellation)
            if ctx is not None:
                tg.start_soon(heartbeat, ctx)
            try:
                result, error = await anyio.to_thread.run_sync(work), None
            except Exception as exc:  # Reraise outside the task group to preserve the original message.
                result, error = None, exc
            finally:
                tg.cancel_scope.cancel()
    finally:
        request_cancelled.reset(token)
    # The client cancelled this call (notifications/cancelled) while the worker ran. The SDK has answered the request
    # already and skips its own answer only when the handler ends with the cancellation exception. Returning the
    # result, or the worker's "cancelled" BridgeError, made it answer a second time: "Request already responded to"
    # ended the whole server. The worker has finished at this point, so nothing is left running; an edit's outcome
    # stays in Civil 3D's ledger (get_edit_status with the same request_id).
    await anyio.lowlevel.checkpoint_if_cancelled()
    if error is not None:
        raise error
    return result


READ_ONLY = ToolAnnotations(title="Civil 3D (read)", readOnlyHint=True, destructiveHint=False, idempotentHint=True, openWorldHint=True)
READ_WRITE = ToolAnnotations(title="Civil 3D", readOnlyHint=False, destructiveHint=True, idempotentHint=False, openWorldHint=True)
EDIT_ONLY = ToolAnnotations(title="Civil 3D (edit)", readOnlyHint=False, destructiveHint=True, idempotentHint=False, openWorldHint=True)
IMPORT_ONLY = ToolAnnotations(title="Civil 3D (import)", readOnlyHint=False, destructiveHint=True, idempotentHint=False, openWorldHint=True)

def create_server(*, read_only: bool = False, remote: bool = False) -> FastMCP:
    # WARNING: at the default INFO the SDK writes a line per request to stderr, which the client keeps in its log file.
    mcp = FastMCP("civil3d", log_level="WARNING")
    # FastMCP (1.x) takes no version, so initialize reported the SDK's version ("1.30.0", or "unknown" in the packaged
    # exe) as serverInfo.version. The low-level server holds it; skip silently if a later SDK moves the attribute.
    low_level = getattr(mcp, "_mcp_server", None)
    if low_level is not None and hasattr(low_level, "version"):
        low_level.version = __version__
    split = _env_flag("C3D_MCP_SPLIT")

    if read_only or split:
        @mcp.tool(name="civil3d_read", description=catalog.tool_description("read"), annotations=READ_ONLY)
        async def civil3d_read(action: str, ctx: Context, params: dict[str, Any] | None = None) -> Any:
            return _reply(await _off_loop(ctx, functools.partial(
                _dispatch, action, params, allow_read=True, allow_edit=False,
                include_edit_help=not read_only, remote=remote)))

    if not read_only and split:
        @mcp.tool(name="civil3d_edit", description=catalog.tool_description("edit"), annotations=EDIT_ONLY)
        async def civil3d_edit(operations: list[dict[str, Any]], target: DrawingTarget, request_id: str, ctx: Context,
                               dry_run: StrictBool = False) -> Any:
            return _reply(await _off_loop(ctx, functools.partial(
                _dispatch, "edit", {"operations": operations, "target": target, "request_id": request_id, "dry_run": dry_run},
                allow_read=False, allow_edit=True, remote=remote)))

        @mcp.tool(name="civil3d_import", description=catalog.tool_description("import"), annotations=IMPORT_ONLY)
        async def civil3d_import(action: str, ctx: Context, params: dict[str, Any] | None = None) -> Any:
            if (action or "").strip() not in catalog.IMPORT_ACTIONS:
                raise ValueError(f"civil3d_import runs {', '.join(sorted(catalog.IMPORT_ACTIONS))} only.")
            return _reply(await _off_loop(ctx, functools.partial(
                _dispatch, action, params, allow_read=False, allow_edit=True, remote=remote)))

    if not read_only and not split:
        @mcp.tool(name="civil3d", description=catalog.tool_description("all"), annotations=READ_WRITE)
        async def civil3d(action: str, ctx: Context, params: dict[str, Any] | None = None) -> Any:
            return _reply(await _off_loop(ctx, functools.partial(
                _dispatch, action, params, allow_read=True, allow_edit=True, remote=remote)))

    _refuse_extra_arguments(mcp)
    _register_resources(mcp, include_edits=not read_only)
    return mcp


def _refuse_extra_arguments(mcp: FastMCP) -> None:
    """Refuse tool arguments beside the declared ones. FastMCP drops them: {"action": "list_pipes", "network_name": "S"}
    (the parameter beside 'action' instead of inside 'params') ran without the filter, and a 'target' put there was lost,
    so the read went to whichever drawing was active. Uses the SDK's tool table, which has no public form; if a later
    SDK changes it the server still starts, with the old lenient behaviour and a line on stderr."""
    if _lenient():
        return
    try:
        for tool in mcp._tool_manager.list_tools():
            model = tool.fn_metadata.arg_model
            model.model_config["extra"] = "forbid"
            model.model_rebuild(force=True)
            tool.parameters["additionalProperties"] = False
    except Exception as exc:  # noqa: BLE001
        print(f"Civil 3D MCP: extra tool arguments are not refused with this MCP SDK ({exc!r}).", file=sys.stderr)


def help_index(*, include_edits: bool) -> dict[str, Any]:
    """civil3d://help: every action and edit operation by group, with how to read one entry."""
    def names(groups: dict) -> dict[str, list[str]]:
        return {title: list(group) for title, group in groups.items()}
    local = {k: v for k, v in catalog.LOCAL_ACTIONS.items() if include_edits or k not in catalog.IMPORT_ACTIONS}
    data: dict[str, Any] = {
        "howTo": "Read civil3d://help/<name> (or call help with topic=<name>; several: comma-separated) for one "
                 "action's or edit operation's full summary and parameters.",
        "readActions": names(catalog.READ_GROUPS), "localActions": list(local),
    }
    if include_edits:
        data["editOperations"] = names(catalog.EDIT_GROUPS)
    return data


def _register_resources(mcp: FastMCP, *, include_edits: bool) -> None:
    """MCP resources (roadmap #80): the catalogue entries the shorter tool description leaves out, and the drawing state.
    Clients that read resources take what they need; the help action returns the same data for clients that do not."""

    @mcp.resource("civil3d://help", name="civil3d-help-index", mime_type="application/json",
                  description="Every Civil 3D action and edit operation by group; read civil3d://help/<name> for one entry.")
    def help_resource() -> str:
        return json.dumps(help_index(include_edits=include_edits), ensure_ascii=False)

    @mcp.resource("civil3d://help/{topic}", name="civil3d-help-topic", mime_type="application/json",
                  description="One action's or edit operation's summary and parameters (several names: comma-separated).")
    def help_topic(topic: str) -> str:
        return json.dumps(catalog.help_data(urllib.parse.unquote(topic), include_edits=include_edits), ensure_ascii=False)

    @mcp.resource("civil3d://drawing", name="civil3d-drawing", mime_type="application/json",
                  description="The drawing open in Civil 3D now: path, units, object counts, drawing target (get_drawing_info).")
    async def drawing_resource() -> str:
        try:
            info = await _off_loop(None, functools.partial(call, "get_drawing_info", {}))
        except BridgeError as exc:
            info = {"unreachable": str(exc)}
        return json.dumps(info, ensure_ascii=False)


MIN_SDK = (1, 23)
__version__ = "0.33.0"   # keep in step with plugin/BridgeInfo.cs (tests/smoke_test.py checks it)


def _require_sdk() -> None:
    """Refuse to start on an MCP SDK older than the oldest one the suites were run on (1.23). 1.9 - 1.18 serialise a
    CallToolResult(isError=True) as plain text with isError=false, so a denied or rolled-back edit would reach the client
    as a success (audit 0.23 H-1); 1.19 - 1.22 are untested, and 1.19.0 does not import with pydantic 2.14 (audit 0.28)."""
    import importlib.metadata as metadata
    try:
        text = metadata.version("mcp")
    except metadata.PackageNotFoundError:
        return                                     # frozen exe without metadata: built from requirements.txt
    parts = []
    for piece in text.split(".")[:2]:
        digits = "".join(ch for ch in piece if ch.isdigit())
        parts.append(int(digits) if digits else 0)
    if tuple(parts) < MIN_SDK:
        print(f"Civil 3D MCP needs the MCP Python SDK {MIN_SDK[0]}.{MIN_SDK[1]} or later (found {text}): older versions are "
              "untested or report failed edits as successes. Run: pip install -r requirements.lock", file=sys.stderr)
        sys.exit(2)


def run_stdio(mcp: FastMCP) -> None:
    """Serve MCP on stdin / stdout with streams of our own, and point sys.stdout at stderr while it runs.

    The SDK's stdio_server() wraps sys.stdout.buffer itself, so before this a stray print() anywhere in the process
    (this server, openpyxl, a future module) went to the same buffer as the JSON-RPC frames and could split one. Now
    only the SDK holds the protocol stream; print() lands in the client's log. newline="\n" keeps the frames LF-only on
    Windows as well. closefd=False: the bundled launcher still owns and flushes the original handles.
    """
    from io import TextIOWrapper
    from mcp.server.stdio import stdio_server

    proto_in = TextIOWrapper(open(sys.stdin.fileno(), "rb", closefd=False), encoding="utf-8", errors="replace")
    proto_out = TextIOWrapper(open(sys.stdout.fileno(), "wb", closefd=False), encoding="utf-8", newline="\n")
    low_level = mcp._mcp_server   # FastMCP.run_stdio_async does exactly this with the SDK's own default streams

    async def serve() -> None:
        async with stdio_server(anyio.wrap_file(proto_in), anyio.wrap_file(proto_out)) as (read_stream, write_stream):
            await low_level.run(read_stream, write_stream, low_level.create_initialization_options())

    saved = sys.stdout
    sys.stdout = sys.stderr
    try:
        anyio.run(serve)
    finally:
        sys.stdout = saved
        try:
            proto_out.flush()
        except (OSError, ValueError):
            pass


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Civil 3D stdio MCP server")
    parser.add_argument("--read-only", action="store_true", help="Expose only drawing reads and checks, even when C3D_MCP_SPLIT is set.")
    parser.add_argument("--remote", action="store_true",
                        help="The client is not on this PC (a tunnel): files can be named only inside policy.json's allowedRoots.")
    parser.add_argument("--configure-clients", nargs="?", const="", metavar="COMMAND",
                        help="add civil3d to Claude Desktop, Codex, and Gemini (COMMAND: path of the installed server; default this one)")
    parser.add_argument("--remove-clients", action="store_true", help="remove civil3d from Claude Desktop, Codex, and Gemini")
    parser.add_argument("--run-chatgpt-tunnel", action="store_true",
                        help="run OpenAI's tunnel-client with this server, read-only, for ChatGPT in a browser")
    cli, unknown = parser.parse_known_args()
    options = [a for a in unknown if a.startswith("-")]
    if options:
        # A mistyped option must not be dropped: "--readonly" for "--read-only" would start a server that can edit.
        print(f"Unknown option(s): {' '.join(options)}. See --help.", file=sys.stderr)
        sys.exit(2)
    if unknown:
        # e.g. a server.py path left in the client's config from a source install: starting anyway beats a client
        # that only reports "could not start"; install.bat removes such leftovers.
        print(f"Ignoring unknown arguments: {' '.join(unknown)}", file=sys.stderr)
    if cli.run_chatgpt_tunnel:
        import chatgpt_tunnel
        sys.exit(chatgpt_tunnel.run())
    if cli.configure_clients is not None or cli.remove_clients:
        import client_config
        if cli.remove_clients:
            sys.exit(client_config.run(None))
        if cli.configure_clients:
            entry = {"command": cli.configure_clients}
        elif getattr(sys, "frozen", False):
            entry = {"command": sys.executable}
        else:
            entry = {"command": sys.executable, "args": [os.path.abspath(__file__)]}
        sys.exit(client_config.run(entry))
    _require_sdk()
    run_stdio(create_server(read_only=cli.read_only, remote=cli.remote))
else:
    mcp = create_server()
