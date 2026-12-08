"""Offline tests of 0.23: the server's file policy, the bridge client's deadline and cancellation, the SDK guard.

    python tests/policy_test.py
"""
from __future__ import annotations

import json
import os
import socket
import sys
import tempfile
import threading
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "server"))
import bridge_client  # noqa: E402
import filepolicy  # noqa: E402
import qa  # noqa: E402


def refused(fn, *needles: str) -> str:
    try:
        fn()
    except (ValueError, bridge_client.BridgeError) as exc:
        text = str(exc)
        assert all(n.lower() in text.lower() for n in needles), f"expected {needles} in: {text}"
        return text
    raise AssertionError(f"not refused: {fn}")


def file_policy() -> None:
    with tempfile.TemporaryDirectory() as tmp:
        tmp = str(Path(tmp).resolve())
        inside, outside = Path(tmp, "jobs"), Path(tmp, "elsewhere")
        inside.mkdir(); outside.mkdir()
        good, bad = inside / "export.csv", outside / "export.csv"
        good.write_text("Label,X\nMH-1,1\n", encoding="utf-8")
        bad.write_text("Label,X\nMH-1,1\n", encoding="utf-8")
        policy = Path(tmp, "policy.json")
        os.environ["C3D_POLICY_FILE"] = str(policy)
        os.environ["LOCALAPPDATA"] = str(Path(tmp, "local"))
        Path(tmp, "local", "C3dMcpBridge").mkdir(parents=True)
        token = Path(tmp, "local", "C3dMcpBridge", "bridge.json")
        token.write_text("{}", encoding="utf-8")

        # no policy file: any absolute file, never the bridge folder
        assert filepolicy.allowed_roots() is None
        assert filepolicy.readable(str(good), "path") == good.resolve()
        assert filepolicy.readable(str(bad), "path") == bad.resolve()
        refused(lambda: filepolicy.readable("export.csv", "path"), "full path")
        refused(lambda: filepolicy.readable("~/export.csv", "path"), "full path")
        refused(lambda: filepolicy.readable(None, "path"), "give path")
        refused(lambda: filepolicy.readable("\\\\.\\C:\\x.csv", "path"), "device")
        refused(lambda: filepolicy.readable(" \\\\.\\C:\\x.csv", "path"), "device")
        refused(lambda: filepolicy.readable(str(good) + ":hidden", "path"), "alternate data stream")
        refused(lambda: filepolicy.readable(str(token), "path"), "bridge's own folder")
        refused(lambda: filepolicy.readable(str(inside / "missing.csv"), "path"), "not found")

        # with a policy: only under the roots, also through '..'
        policy.write_text(json.dumps({"allowedRoots": [str(inside)]}), encoding="utf-8")
        assert filepolicy.readable(str(good), "path") == good.resolve()
        refused(lambda: filepolicy.readable(str(bad), "path"), "outside the folders")
        refused(lambda: filepolicy.readable(str(inside / ".." / "elsewhere" / "export.csv"), "path"), "outside the folders")
        sibling = Path(tmp, "jobs-old"); sibling.mkdir()
        (sibling / "export.csv").write_text("x", encoding="utf-8")
        refused(lambda: filepolicy.readable(str(sibling / "export.csv"), "path"), "outside the folders")   # not a prefix match

        # a network path on a share no root names is refused before resolve(), which would contact its server
        policy.write_text(json.dumps({"allowedRoots": [str(inside), "//allowed/share/jobs"]}), encoding="utf-8")
        contacted: list[str] = []
        real_resolve = Path.resolve
        real_is_file = Path.is_file
        def spy(self, *a, **k):
            if str(self).startswith(("//", "\\\\")):
                contacted.append(str(self))
                return self   # do not send real SMB traffic to fake test hosts on Windows
            return real_resolve(self, *a, **k)
        def spy_is_file(self, *a, **k):
            if str(self).startswith(("//", "\\\\")):
                return False
            return real_is_file(self, *a, **k)
        Path.resolve = spy
        Path.is_file = spy_is_file
        try:
            refused(lambda: filepolicy.readable("//outside/x~1/a.csv", "path"), "outside the folders")
            refused(lambda: filepolicy.readable("//OUTSIDE/share/a.csv", "path"), "outside the folders")
            for bare in ("\\\\outside\\", "//outside/", "//outside"):   # a server without a share
                refused(lambda: filepolicy.readable(bare, "path"), "outside the folders")
            assert contacted == [], contacted
            # same share: the usual check. Windows compares names without case ("not found"); Linux does not (outside).
            refused(lambda: filepolicy.readable("//Allowed/Share/jobs/missing.csv", "path"),
                    *(("not found",) if os.name == "nt" else ()))
            assert contacted, "a listed share goes on to the usual check"
            assert filepolicy._share("\\\\Srv\\Share\\a\\b.dwg") == "\\\\srv\\share"
            assert filepolicy._share("C:\\x\\y.dwg") is None and filepolicy._share("\\\\srv") is None
            policy.unlink()
            refused(lambda: filepolicy.readable("//nopolicy/share/missing.csv", "path"), "not found")   # no policy: allowed as before
        finally:
            Path.resolve = real_resolve
            Path.is_file = real_is_file

        # an unusable policy refuses everything
        for text in ("{not json", json.dumps({"allowedRoots": []}), json.dumps({"allowedRoots": ["relative"]}), json.dumps([1])):
            policy.write_text(text, encoding="utf-8")
            refused(lambda: filepolicy.readable(str(good), "path"), "not usable")
        policy.unlink()
        policy.mkdir()
        refused(lambda: filepolicy.readable(str(good), "path"), "not usable", "regular file")
        policy.rmdir()
        policy.write_bytes(b" " * (filepolicy.MAX_POLICY_BYTES + 1))
        refused(lambda: filepolicy.readable(str(good), "path"), "not usable", "too large")
        policy.unlink()

        # size and row limits
        old_bytes, old_rows = filepolicy.MAX_INPUT_BYTES, filepolicy.MAX_ROWS
        try:
            filepolicy.MAX_INPUT_BYTES = 4
            refused(lambda: filepolicy.readable(str(good), "path"), "limit")
            filepolicy.MAX_INPUT_BYTES, filepolicy.MAX_ROWS = old_bytes, 3
            assert list(filepolicy.bounded(range(3), "t")) == [0, 1, 2]
            refused(lambda: list(filepolicy.bounded(range(4), "t")), "more than 3 rows")
        finally:
            filepolicy.MAX_INPUT_BYTES, filepolicy.MAX_ROWS = old_bytes, old_rows
    print("file policy ok: roots, '..', sibling folders, unlisted network shares refused before contact, bridge folder, device paths, broken policy, size and row limits")


class SlowBridge:
    """A bridge that accepts a request and then answers late, in pieces, or never."""

    def __init__(self, tmp: str, behaviour: str):
        self.behaviour = behaviour
        self.sock = socket.socket()
        self.sock.bind(("127.0.0.1", 0))
        self.sock.listen(4)
        self.file = Path(tmp, f"bridge-{behaviour}.json")
        self.file.write_text(json.dumps({"port": self.sock.getsockname()[1], "token": "t", "session_id": "s"}), encoding="utf-8")
        self.closed_by_client = threading.Event()
        threading.Thread(target=self.serve, daemon=True).start()

    def serve(self) -> None:
        try:
            conn, _ = self.sock.accept()
            with conn:
                request = json.loads(conn.makefile("rb").readline())
                if self.behaviour == "drip":
                    # one byte every 0.2 s: each recv succeeds, so only a whole-call deadline can end the wait
                    reply = json.dumps({"id": request["id"], "ok": True, "result": {"x": "y" * 400}}).encode()
                    try:
                        for b in reply:
                            conn.sendall(bytes([b]))
                            time.sleep(0.2)
                    except OSError:
                        self.closed_by_client.set()
                else:   # silent
                    conn.settimeout(30)
                    try:
                        if conn.recv(1) == b"":
                            self.closed_by_client.set()
                    except OSError:
                        self.closed_by_client.set()
        finally:
            self.sock.close()


def deadline_and_cancellation() -> None:
    with tempfile.TemporaryDirectory() as tmp:
        # 1. a trickling reply ends at the deadline, not after len(reply) * 0.2 s
        drip = SlowBridge(tmp, "drip")
        os.environ["C3D_BRIDGE_FILE"] = str(drip.file)
        started = time.monotonic()
        refused(lambda: bridge_client.call("list_layers", timeout=1.5), "did not answer within 2 s")
        took = time.monotonic() - started
        assert took < 4, f"the deadline did not bound a trickling reply ({took:.1f} s)"

        # 2. a cancelled read is abandoned at once
        silent = SlowBridge(tmp, "silent")
        os.environ["C3D_BRIDGE_FILE"] = str(silent.file)
        stop = threading.Event()
        outcome: dict[str, object] = {}

        def reader() -> None:
            token = bridge_client.request_cancelled.set(stop)
            try:
                bridge_client.call("list_layers", timeout=60)
            except bridge_client.BridgeError as exc:
                outcome["error"] = str(exc)
            finally:
                bridge_client.request_cancelled.reset(token)

        worker = threading.Thread(target=reader, daemon=True)
        worker.start()
        time.sleep(0.4)
        started = time.monotonic()
        stop.set()
        worker.join(5)
        assert not worker.is_alive(), "a cancelled read kept its worker thread"
        assert time.monotonic() - started < 2 and "cancelled" in str(outcome.get("error")), outcome
        assert silent.closed_by_client.wait(3), "the abandoned read did not close its connection"

        # 3. an edit is never abandoned on cancellation: it waits for its outcome
        silent2 = SlowBridge(tmp, "silent")
        os.environ["C3D_BRIDGE_FILE"] = str(silent2.file)
        stop2 = threading.Event()
        result: dict[str, object] = {}

        def editor() -> None:
            token = bridge_client.request_cancelled.set(stop2)
            try:
                bridge_client.call("edit", {"operations": [{"op": "layer_create", "name": "x"}],
                                            "target": {"session_id": "11111111-1111-1111-1111-111111111111",
                                                       "drawing_id": "22222222-2222-2222-2222-222222222222"},
                                            "request_id": "33333333-3333-3333-3333-333333333333"}, timeout=2.0)
            except bridge_client.BridgeError as exc:
                result["error"] = str(exc)
            finally:
                bridge_client.request_cancelled.reset(token)

        # the session check needs the descriptor's session to match
        silent2.file.write_text(json.dumps({"port": silent2.sock.getsockname()[1], "token": "t",
                                            "session_id": "11111111-1111-1111-1111-111111111111"}), encoding="utf-8")
        worker = threading.Thread(target=editor, daemon=True)
        worker.start()
        time.sleep(0.5)
        stop2.set()
        worker.join(0.8)
        assert worker.is_alive(), "a cancelled edit was abandoned before its outcome was known"
        worker.join(5)
        assert "Edit outcome is unknown" in str(result.get("error")), result
    print("bridge client ok: one deadline per call, cancelled reads abandoned, edits wait for their outcome")


def regex_bounds() -> None:
    refused(lambda: qa.check_layer_names("a" * 301), "limit is 300")
    refused(lambda: qa.check_layer_names("("), "invalid regular expression")
    print("layer QA ok: pattern size bounded before any bridge call")


def sdk_guard() -> None:
    import importlib.metadata as metadata
    import server
    real = metadata.version
    try:
        metadata.version = lambda name: "1.18.0" if name == "mcp" else real(name)
        try:
            server._require_sdk()
        except SystemExit as exc:
            assert exc.code == 2
        else:
            raise AssertionError("an SDK that loses isError was accepted")
        metadata.version = lambda name: "1.22.0" if name == "mcp" else real(name)
        try:
            server._require_sdk()
        except SystemExit as exc:
            assert exc.code == 2
        else:
            raise AssertionError("an untested SDK (1.22) was accepted")
        metadata.version = lambda name: "1.23.0" if name == "mcp" else real(name)
        server._require_sdk()
    finally:
        metadata.version = real
    requirement = (Path(__file__).resolve().parent.parent / "server" / "requirements.txt").read_text(encoding="utf-8")
    assert "mcp[cli]>=1.23" in requirement, "requirements.txt allows an MCP SDK older than the oldest tested one"
    folder = Path(__file__).resolve().parent.parent
    lock = (folder / "server" / "requirements.lock").read_text(encoding="utf-8")
    pins = [line for line in lock.splitlines() if line.strip() and not line.startswith("#")]
    assert pins and all("==" in line for line in pins), "requirements.lock must pin every package with =="
    assert any(line.startswith("mcp[cli]==") for line in pins), "requirements.lock does not pin the MCP SDK"
    for script in ("build_package.bat", "setup_server.bat"):
        assert "requirements.lock" in (folder / script).read_text(encoding="utf-8"), f"{script} does not install from the lock file"
    print("SDK guard ok: 1.18 and 1.22 refused, 1.23 accepted, requirements.txt agrees, the build installs from the lock file")


def remote_guard() -> None:
    """--remote (the ChatGPT tunnel): files can be named only when policy.json sets allowedRoots; flags fail closed."""
    import subprocess
    import server
    with tempfile.TemporaryDirectory() as tmp:
        policy = Path(tmp, "policy.json")
        os.environ["C3D_POLICY_FILE"] = str(policy)
        os.environ["C3D_BRIDGE_FILE"] = str(Path(tmp, "no-bridge.json"))
        server._remote = True
        try:
            for action, params in (("inspect_file", {"path": "C:\\Users\\x\\secret.dwg"}),
                                   ("list_entities", {"path": "D:\\other\\job.dwg", "limit": 5}),
                                   ("sewergems_check", {"manholes_csv": "C:\\x\\m.csv"}),
                                   ("pp_sheets_plan", {"template": "C:\\x\\t.dwt"}),
                                   ("edit", {"operations": [{"op": "xref_attach", "path": "C:\\x\\a.dwg"}]}),
                                   ("edit", {"operations": [{"op": "corridor_transitions_set", "corridor": "C", "export_csv": "C:\\x\\t.csv"}]}),
                                   ("edit", {"operations": [{"op": "pay_items_set", "pay_item_file": {"path": "C:\\x\\p.csv", "categorization": "C:\\x\\c.xml"}}]}),
                                   ("edit", {"operations": [{"op": "quantity_report", "path": "C:\\x\\r.html", "stylesheet": "C:\\x\\s.xsl"}]})):
                refused(lambda: server._dispatch(action, params, True, True), "remote client", "policy.json")
            # deeply nested payload in remote mode fails closed instead of silently skipping inspection
            deep: dict[str, object] = {"path": "C:\\Users\\x\\secret.dwg"}
            for _ in range(10):
                deep = {"nested": deep}
            refused(lambda: server._dispatch("edit", deep, True, True), "nested too deeply")
            # pp_sheets_create refuses dry_run both at dispatch and inside sheets.build
            refused(lambda: server._dispatch("pp_sheets_create", {"template": "C:\\x\\t.dwg", "dry_run": True}, True, True, remote=False), "unknown parameter", "dry_run")
            import sheets
            refused(lambda: sheets.build({"template": "C:\\x\\t.dwg", "dry_run": True}), "does not support dry_run")
            # no file named: the request goes on to the bridge (which is not running here)
            refused(lambda: server._dispatch("list_layers", {"limit": 5}, True, False), "not reachable")
            refused(lambda: server._dispatch("list_catchments", {"flow_path": True}, True, False), "not reachable")
            # with allowed roots the guard steps aside; the policy itself then decides
            policy.write_text(json.dumps({"allowedRoots": [tmp]}), encoding="utf-8")
            outside = str(Path(tmp).resolve().parent / "outside-the-roots.csv")
            refused(lambda: server._dispatch("sewergems_check", {"manholes_csv": outside}, True, False), "outside the folders")
            server._remote = False
            policy.unlink()
            refused(lambda: server._dispatch("inspect_file", {"path": "C:\\x\\a.dwg"}, True, False), "not reachable")
        finally:
            server._remote = False
    # every parameter the plugin opens as a file is one the guard knows (0.28 added four that it did not)
    import re
    plugin = Path(__file__).resolve().parent.parent / "plugin"
    opened = {name for source in plugin.rglob("*.cs")
              for name in re.findall(r'NeedFullPath\(\s*\w+\s*,\s*"(\w+)"', source.read_text(encoding="utf-8-sig"))}
    assert opened and opened <= server.FILE_PARAMS, f"file parameters the remote guard does not know: {sorted(opened - server.FILE_PARAMS)}"
    script = str(Path(__file__).resolve().parent.parent / "server" / "server.py")
    done = subprocess.run([sys.executable, script, "--readonly"], capture_output=True, text=True, timeout=60, stdin=subprocess.DEVNULL)
    assert done.returncode == 2 and "Unknown option" in done.stderr and done.stdout == "", (done.returncode, done.stderr[:200])
    tunnel = (Path(__file__).resolve().parent.parent / "server" / "chatgpt_tunnel.py").read_text(encoding="utf-8")
    assert "--read-only --remote" in tunnel, "the tunnel must start the server in remote mode"
    print("remote mode ok: file parameters refused without allowedRoots, a mistyped option stops the server")


if __name__ == "__main__":
    file_policy()
    deadline_and_cancellation()
    regex_bounds()
    sdk_guard()
    remote_guard()
    print("\nALL OK")
