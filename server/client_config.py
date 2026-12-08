"""Add or remove the "civil3d" server in the MCP clients on this PC (install.bat / uninstall.bat).

    c3d-mcp-server.exe --configure-clients <path of the installed exe>
    c3d-mcp-server.exe --remove-clients
    server.py --configure-clients                 entry for this python + server.py (development)

Done in Python rather than PowerShell: company Group Policy often blocks PowerShell scripts. Every file is backed up,
merged (other servers such as sap2000 and revit, and other settings, are kept), written, then read back to confirm.
An existing civil3d entry keeps its env and the --read-only flag; other args (e.g. a server.py path left from a
source install, which the exe refuses) are removed. Codex, Gemini CLI / Gemini Code Assist, and Antigravity also get
env C3D_MCP_SPLIT = "1" (separate civil3d_read / civil3d_edit / civil3d_import tools) unless the entry already sets it.
Exit code 0 when every client found was handled.

Claude Desktop reads its settings from one of:
  %LOCALAPPDATA%\\Claude-Data\\claude_*\\claude_desktop_config.json            Claude Desktop 6.x (the one it reads now)
  %APPDATA%\\Claude\\claude_desktop_config.json                               classic installer (older versions)
  %LOCALAPPDATA%\\Packages\\Claude_*\\LocalCache\\Roaming\\Claude\\...            Microsoft Store app (older versions)
All that exist are updated, so the entry is found whichever version runs.
Codex: ~/.codex/config.toml (or %CODEX_HOME%\\config.toml).
Gemini CLI / Gemini Code Assist: ~/.gemini/settings.json (or %GEMINI_CLI_HOME%\\.gemini\\settings.json).
Google Antigravity: ~/.gemini/config/mcp_config.json and ~/.gemini/antigravity/mcp_config.json (when those folders exist).
Claude Desktop keeps its settings in memory and may write them back over this change: install.bat stops while it runs.
"""
from __future__ import annotations

import json
import os
import uuid
from pathlib import Path
from typing import Any

KEY = "civil3d"
# Arguments the packaged exe understands and an existing entry may keep. Anything else (e.g. the path of server.py left
# from a source install) would make the exe exit with "unrecognized arguments", so it is dropped.
KEEP_ARGS = ("--read-only",)
SPLIT_ENV = {"C3D_MCP_SPLIT": "1"}


def _merge_args(previous: object, entry: dict[str, Any]) -> list[str] | None:
    """Use the new launcher arguments and keep an existing read-only setting."""
    args = list(entry.get("args") or [])
    old = previous if isinstance(previous, list) else []
    args.extend(flag for flag in KEEP_ARGS if flag in old and flag not in args)
    return args or None


def _env(name: str) -> Path | None:
    value = os.environ.get(name)
    return Path(value) if value else None


def _home() -> Path:
    return _env("USERPROFILE") or Path.home()


def claude_files() -> list[Path]:
    appdata, local = _env("APPDATA"), _env("LOCALAPPDATA")
    files: list[Path] = []
    data = local / "Claude-Data" if local else None
    if data and data.is_dir():
        for d in sorted(data.glob("claude_*")):
            if d.is_dir():
                files.append(d / "claude_desktop_config.json")
    packages = sorted((local / "Packages").glob("Claude_*")) if local and (local / "Packages").is_dir() else []
    installed = bool(packages) or bool(local and (local / "AnthropicClaude").is_dir()) or bool(files)
    if appdata and ((appdata / "Claude").is_dir() or installed):
        files.append(appdata / "Claude" / "claude_desktop_config.json")
    for package in packages:
        store = package / "LocalCache" / "Roaming" / "Claude"
        if store.is_dir():
            files.append(store / "claude_desktop_config.json")
    return files


def codex_file() -> Path:
    return (_env("CODEX_HOME") or (_home() / ".codex")) / "config.toml"


def gemini_file() -> Path:
    return (_env("GEMINI_CLI_HOME") or _home()) / ".gemini" / "settings.json"


def antigravity_files() -> list[Path]:
    base = _home() / ".gemini"
    files: list[Path] = []
    for sub in ("antigravity", "config"):
        folder = base / sub
        if folder.is_dir():
            files.append(folder / "mcp_config.json")
    return files


def _backup(path: Path) -> None:
    if path.exists():
        path.with_name(path.name + ".bak-" + uuid.uuid4().hex[:8]).write_bytes(path.read_bytes())


def _write(path: Path, text: str) -> None:
    """Write next to the target, then replace it in one step (a crash never leaves half a file)."""
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_name(path.name + ".tmp-" + uuid.uuid4().hex[:8])
    try:
        tmp.write_text(text, encoding="utf-8")
        os.replace(tmp, path)
    finally:
        if tmp.exists():
            tmp.unlink()


def _json_client(path: Path, entry: dict[str, Any] | None, *, default_env: dict[str, str] | None = None) -> str:
    text = path.read_text(encoding="utf-8-sig") if path.exists() else ""
    try:
        config = json.loads(text) if text.strip() else {}
    except ValueError as exc:
        raise RuntimeError(f"not valid JSON ({exc}); fix it or add the entry by hand") from None
    if not isinstance(config, dict):
        raise RuntimeError("the file is not a JSON object; add the entry by hand")
    servers = config.get("mcpServers", {})
    if not isinstance(servers, dict):
        raise RuntimeError('"mcpServers" is not an object; add the entry by hand')
    if entry is None:
        if KEY not in servers:
            return f"no {KEY} entry"
        _backup(path)
        del servers[KEY]
    else:
        previous = servers.get(KEY, {})
        if not isinstance(previous, dict):
            raise RuntimeError(f'the existing "{KEY}" entry is not an object; fix it by hand')
        updated = {**previous, **entry}          # env, timeout, trust and other keys of an existing entry are kept
        args = _merge_args(previous.get("args"), entry)
        if args is None:
            updated.pop("args", None)
        else:
            updated["args"] = args
        if default_env:
            prev_env = previous.get("env")
            if prev_env is not None and not isinstance(prev_env, dict):
                raise RuntimeError(f'"env" in the existing "{KEY}" entry is not an object; fix it by hand')
            entry_env = entry.get("env")
            if entry_env is not None and not isinstance(entry_env, dict):
                raise RuntimeError('"env" in the entry must be an object')
            updated["env"] = {**default_env, **(prev_env or {}), **(entry_env or {})}
        if KEY in servers and updated == previous:
            return "already configured"
        _backup(path)
        servers[KEY] = updated
    config["mcpServers"] = servers
    _write(path, json.dumps(config, indent=2, ensure_ascii=False) + "\n")
    check = json.loads(path.read_text(encoding="utf-8")).get("mcpServers", {})
    if check.get(KEY) != servers.get(KEY):
        raise RuntimeError("written but not found when read back")
    return "removed" if entry is None else ("updated" if previous else "added")


def _claude(path: Path, entry: dict[str, Any] | None) -> str:
    return _json_client(path, entry)


def _gemini(path: Path, entry: dict[str, Any] | None) -> str:
    # Gemini CLI / Code Assist / Antigravity approve per tool: separate civil3d_read / civil3d_edit / civil3d_import
    # tools let reads be allowed without edits (same as Codex). An existing C3D_MCP_SPLIT value is kept.
    return _json_client(path, entry, default_env=SPLIT_ENV)


def _codex(path: Path, entry: dict[str, Any] | None) -> str:
    import tomlkit
    original = path.read_text(encoding="utf-8-sig")
    doc = tomlkit.parse(original)
    servers = doc.get("mcp_servers")
    if servers is not None and not isinstance(servers, dict):
        raise RuntimeError('"mcp_servers" is not a table; add the entry by hand')
    if entry is None:
        if servers is None or KEY not in servers:
            return f"no {KEY} entry"
        del servers[KEY]
    else:
        if servers is None:
            servers = tomlkit.table(is_super_table=True)
            doc["mcp_servers"] = servers
        target = servers.get(KEY)
        if target is None:
            target = tomlkit.table()
            servers[KEY] = target
        elif not isinstance(target, dict):
            raise RuntimeError(f'the existing "mcp_servers.{KEY}" entry is not a table; fix it by hand')
        target["command"] = entry["command"]     # env and sub-tables of an existing entry are kept
        args = _merge_args(target.get("args"), entry)
        if args is None:
            if "args" in target:
                del target["args"]
        elif list(target.get("args") or []) != args:
            target["args"] = args
        # Codex approves per tool: separate civil3d_read / civil3d_edit tools let reads be allowed without edits
        # (same as the CSI servers' CSI_MCP_SPLIT). An existing value is kept.
        env = target.get("env")
        if env is None:
            env = tomlkit.table()
            target["env"] = env
        elif not isinstance(env, dict):
            raise RuntimeError(f'"env" in "mcp_servers.{KEY}" is not a table; fix it by hand')
        if "C3D_MCP_SPLIT" not in env:
            env["C3D_MCP_SPLIT"] = "1"
    revised = tomlkit.dumps(doc)
    if revised == original:
        return "already configured"
    tomlkit.parse(revised)                         # must still be valid TOML
    _backup(path)
    _write(path, revised)
    return "removed" if entry is None else "configured"


def run(entry: dict[str, Any] | None) -> int:
    """entry: {"command": ..., "args"?: [...]} to add, or None to remove. Prints one line per client."""
    failed_clients: set[str] = set()
    files = claude_files()
    if not files:
        print("  Claude Desktop: not installed for this user (no Claude folder or app found)")
    for path in files:
        try:
            print(f"  Claude Desktop: {_claude(path, entry)}: {path}")
        except Exception as exc:  # noqa: BLE001 - report every client, then fail at the end
            failed_clients.add("claude")
            print(f"  Claude Desktop: FAILED: {path}: {exc}")

    codex = codex_file()
    if codex.exists():
        try:
            print(f"  Codex: {_codex(codex, entry)}: {codex}")
        except Exception as exc:  # noqa: BLE001
            failed_clients.add("codex")
            print(f"  Codex: FAILED: {codex}: {exc}")
    elif entry is not None:
        print(f"  Codex: not installed for this user (no {codex})")

    gemini = gemini_file()
    if gemini.exists() or (entry is not None and gemini.parent.is_dir()):
        try:
            print(f"  Gemini CLI: {_gemini(gemini, entry)}: {gemini}")
        except Exception as exc:  # noqa: BLE001
            failed_clients.add("gemini")
            print(f"  Gemini CLI: FAILED: {gemini}: {exc}")
    elif entry is not None:
        print(f"  Gemini CLI: not installed for this user (no {gemini.parent})")

    for agy in antigravity_files():
        if entry is None and not agy.exists():
            continue
        try:
            print(f"  Antigravity: {_gemini(agy, entry)}: {agy}")
        except Exception as exc:  # noqa: BLE001
            failed_clients.add("gemini")
            print(f"  Antigravity: FAILED: {agy}: {exc}")

    if failed_clients and entry is not None:
        if "claude" in failed_clients:
            print('  Add the entry by hand: Claude Desktop > Settings > Developer > Edit Config, inside "mcpServers": '
                  + json.dumps({KEY: entry}))
        if "gemini" in failed_clients:
            gemini_entry = {**entry, "env": {**SPLIT_ENV, **(entry.get("env") or {})}}
            print('  Add the entry by hand: Gemini (~/.gemini/settings.json; Antigravity: ~/.gemini/config/mcp_config.json), inside "mcpServers": '
                  + json.dumps({KEY: gemini_entry}))
        if "codex" in failed_clients:
            print(f"  Add the entry by hand: Codex (~/.codex/config.toml), under [mcp_servers.{KEY}]")
    return 1 if failed_clients else 0
