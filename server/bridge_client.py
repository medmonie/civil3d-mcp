"""Talks to the C3dMcpBridge plugin inside Civil 3D over 127.0.0.1.

Connection details (port + per-session token) are read from %LOCALAPPDATA%\\C3dMcpBridge\\bridge.json on every
call, so restarting Civil 3D never requires reconfiguring anything.
"""
from __future__ import annotations

import json
import os
import socket
import time
import uuid
from contextvars import ContextVar
from pathlib import Path
from threading import Event
from typing import Any

from typing_extensions import TypedDict

READ_TIMEOUT = 90.0     # the plugin gives up waiting for a busy Civil 3D after 30 s
EDIT_TIMEOUT = 630.0    # an edit may wait for the one-time permission dialog (the plugin stops honouring it at 9 min)
MAX_DISCOVERY_BYTES = 16 * 1024
MAX_REQUEST_BYTES = 4 * 1024 * 1024     # one request line; the plugin's BridgeServer.MaxRequestChars
MAX_OPERATIONS = 500                    # operations per edit; the plugin's EditEngine.MaxOperations
MAX_REPLY_BYTES = 32 * 1024 * 1024
request_cancelled: ContextVar[Event | None] = ContextVar("request_cancelled", default=None)


class BridgeError(RuntimeError):
    pass


class DrawingTarget(TypedDict):
    session_id: str
    drawing_id: str


def _uuid(value: Any, name: str) -> str:
    try:
        parsed = uuid.UUID(value) if isinstance(value, str) else None
    except ValueError:
        parsed = None
    if parsed is None or parsed.int == 0:
        raise ValueError(f"'{name}' must be a non-empty UUID.")
    return str(parsed)


def drawing_target(params: dict[str, Any]) -> DrawingTarget:
    target = params.get("target")
    if not isinstance(target, dict):
        raise ValueError("A drawing target is required. Read get_drawing_info and reuse its target.")
    return DrawingTarget(session_id=_uuid(target.get("session_id"), "session_id"),
                         drawing_id=_uuid(target.get("drawing_id"), "drawing_id"))


def edit_request_id(params: dict[str, Any]) -> str:
    return _uuid(params.get("request_id"), "request_id")


def bridge_file() -> Path:
    override = os.environ.get("C3D_BRIDGE_FILE")  # used by the tests
    if override:
        return Path(override)
    base = os.environ.get("LOCALAPPDATA")
    if not base:
        raise BridgeError("LOCALAPPDATA is not set; this server is meant to run on the Windows machine with Civil 3D.")
    return Path(base) / "C3dMcpBridge" / "bridge.json"


def _check_cancelled() -> None:
    stop = request_cancelled.get()
    if stop is not None and stop.is_set():
        raise BridgeError("The MCP call was cancelled before this Civil 3D request was sent.")


CANCEL_POLL_SECONDS = 0.5


def _read_reply(sock: socket.socket, timeout: float, *, abandon_on_cancel: bool) -> bytes:
    """One newline-terminated reply, read against a single monotonic deadline.

    A socket timeout alone applies to each recv, so a reply that trickles in could keep the call alive far beyond
    'timeout'. The deadline bounds the whole wait.

    A read can also be given up when the MCP client cancels the call: the worker thread then returns within
    CANCEL_POLL_SECONDS instead of sitting on the socket until the deadline. An edit is never given up this way,
    because Civil 3D may already be applying it and the caller needs its outcome.
    """
    deadline = time.monotonic() + timeout
    stop = request_cancelled.get() if abandon_on_cancel else None
    buffer = bytearray()
    while True:
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            raise socket.timeout()
        sock.settimeout(min(remaining, CANCEL_POLL_SECONDS) if stop is not None else remaining)
        try:
            chunk = sock.recv(65536)
        except socket.timeout:
            if stop is not None and stop.is_set():
                raise BridgeError("The MCP call was cancelled while waiting for Civil 3D; this read was abandoned.") from None
            continue   # the deadline check above ends the wait
        if not chunk:
            return bytes(buffer)   # the caller reports a missing or incomplete reply
        end = chunk.find(b"\n")
        if end >= 0:
            buffer.extend(chunk[:end + 1])
            return bytes(buffer)
        buffer.extend(chunk)
        if len(buffer) > MAX_REPLY_BYTES:
            return bytes(buffer)


def call(method: str, params: dict[str, Any] | None = None, timeout: float = READ_TIMEOUT) -> Any:
    _check_cancelled()
    params = dict(params or {})
    if params.get("target", ...) is None:
        # "target": null means "no target" to the plugin (J.Has treats null as absent); here it used to count as present
        # and was refused with "A drawing target is required", which is wrong for a read.
        del params["target"]
    target = drawing_target(params) if method in ("edit", "get_edit_status") or "target" in params else None
    if target is not None:
        params["target"] = target
    if method in ("edit", "get_edit_status"):
        params["request_id"] = edit_request_id(params)

    path = bridge_file()
    for attempt in range(3):
        _check_cancelled()
        try:
            with path.open("rb") as discovery:
                raw = discovery.read(MAX_DISCOVERY_BYTES + 1)
            if len(raw) > MAX_DISCOVERY_BYTES:
                raise ValueError("bridge descriptor exceeds its size limit")
            info = json.loads(raw.decode("utf-8"))
            if not isinstance(info, dict):
                raise ValueError("bridge descriptor must be an object")
            port, token = info.get("port"), info.get("token")
            if type(port) is not int or not 1 <= port <= 65535:
                raise ValueError("bridge port must be an integer from 1 to 65535")
            if not isinstance(token, str) or not 1 <= len(token) <= 256:
                raise ValueError("bridge token must be a non-empty string of at most 256 characters")
            break
        except FileNotFoundError:
            raise BridgeError(
                "Civil 3D is not reachable. Start Civil 3D (2024, 2025 or 2027) with the C3dMcpBridge plugin "
                "(type MCPSTATUS in Civil 3D to confirm it is loaded), then try again."
            ) from None
        except (OSError, ValueError, KeyError, TypeError) as exc:
            # The plugin may be rewriting the file (MCPSTATUS, start-up, hand-over on exit): retry briefly.
            if attempt == 2:
                raise BridgeError(f"Cannot read the bridge file {path}: {exc}") from None
            time.sleep(0.1)

    if target is not None:
        if "session_id" not in info:
            raise BridgeError("The loaded Civil 3D add-in does not support drawing targets. Update and restart Civil 3D.")
        if info["session_id"] != target["session_id"]:
            raise BridgeError("The selected Civil 3D session changed. Targeted requests require their original session.")

    request = {"id": uuid.uuid4().hex, "token": token, "method": method, "params": params}
    frame = (json.dumps(request, sort_keys=True, allow_nan=False) + "\n").encode("ascii")
    if len(frame) - 1 > MAX_REQUEST_BYTES:
        raise BridgeError("Civil 3D request exceeds the 4 MiB bridge limit. Split the request into smaller calls.")
    edit_outcome = (f" Edit outcome is unknown. Check get_edit_status with request_id {params['request_id']} "
                    "and the original target before retrying.") if method == "edit" else ""
    try:
        with socket.create_connection(("127.0.0.1", port), timeout=5) as sock:
            sock.settimeout(min(timeout, 30.0))
            _check_cancelled()
            sock.sendall(frame)
            line = _read_reply(sock, timeout, abandon_on_cancel=method != "edit")
    except socket.timeout:
        raise BridgeError(f"Civil 3D did not answer within {timeout:.0f} s.{edit_outcome}") from None
    except OSError as exc:
        raise BridgeError(
            f"Could not reach Civil 3D on port {port} ({exc}). Civil 3D may have been closed; "
            f"if another Civil 3D is open, type MCPSTATUS in it.{edit_outcome}"
        ) from None

    if not line:
        raise BridgeError(f"Civil 3D closed the connection without a reply.{edit_outcome}")
    if len(line) > MAX_REPLY_BYTES:
        raise BridgeError(f"Civil 3D reply exceeds the 32 MiB bridge limit.{edit_outcome}")
    if not line.endswith(b"\n"):
        raise BridgeError(f"Civil 3D closed the connection before the reply was complete.{edit_outcome}")
    try:
        reply = json.loads(line.decode("utf-8"))
    except ValueError as exc:
        raise BridgeError(f"Civil 3D sent an unreadable reply: {exc}.{edit_outcome}") from None
    if not isinstance(reply, dict) or reply.get("id") != request["id"]:
        raise BridgeError(f"Civil 3D sent a reply with an unexpected request ID.{edit_outcome}")
    if type(reply.get("ok")) is not bool:
        raise BridgeError(f"Civil 3D sent a reply without a valid status flag.{edit_outcome}")
    if not reply["ok"]:
        raise BridgeError(f"Civil 3D reported: {reply.get('error', 'unknown error')}")
    if "result" not in reply:
        raise BridgeError(f"Civil 3D sent a success reply without a result.{edit_outcome}")
    result = reply.get("result")
    if not isinstance(result, dict):
        return result
    if isinstance(reply.get("target"), dict):
        result["target"] = reply["target"]
        if method == "get_drawing_info":
            result["new_edit_request_id"] = str(uuid.uuid4())
    if method == "edit":
        result["request_id"] = params["request_id"]
    return result
