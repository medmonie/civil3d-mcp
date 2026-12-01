# Code audit, second pass (0.26.0 working tree)

1 Dec 2026. Tree audited: GitHub `main` at v0.25.1 (`7b3337a`) plus the 14 files changed on the laptop for 0.26.0.

## Executive summary

**Verdict: 0.26.0 is fit to release for clients on the same PC once the three fixes below are built and re-tested.
For the ChatGPT tunnel it was not: a cloud client could read files it should not reach.** No Critical defect.
One High and two Medium defects found and fixed in source. Every 0.23 fix is still in place.

The 0.26.0 package on the laptop (`dist\C3dMcp.zip`, 08:32) was built before these changes and is now behind the
source.

**What was verified**
- Server: `tests\smoke_test.py` ALL OK on the patched tree (cloud, MCP SDK from `requirements.txt`), including a new
  `remote_guard` test in `tests\policy_test.py`.
- Plugin: type-check against the Civil 3D 2027 assemblies, 0 errors, same 25 warnings as before the change.
- Not done: laptop `build.bat` (2024 / 2025 / 2027), any live run, the tunnel with OpenAI's real `tunnel-client`.

**What was read**
- In full: `server.py`, `chatgpt_tunnel.py`, `CommandOps.cs`, `EditRequests.cs`, `Audit.cs`, the request dispatcher
  in `BridgeServer.cs`.
- As diffs against the audited 0.23 files: `EditEngine.cs`, `EditContext.cs`, `J.cs`, `FilePolicy.cs`,
  `bridge_client.py`, `filepolicy.py`; and the 0.26 diffs of `Styles.cs` and `DocumentOps.cs`.
  `BridgeServer.cs`, `EditRequests.cs`, `MainThread.cs`, `WriteGate.cs`, `DrawingTarget.cs`, `Db.cs`, `Plugin.cs` are
  unchanged since 0.23.
- By script: catalogue against plugin (87 reads, 172 operations, no mismatch), file-taking parameters, description
  sizes, whole-number parameters, the 0.23 fixes.
- **Not read:** `LabelPackOps.cs`, `SectionLabelOps.cs` and the `SheetOps.cs` changes (the new 0.26 code),
  `model_compare.py`, the body of `client_config.py`, `sheets.py`, `sewergems.py`, `watergems.py`, and the 0.24 - 0.25
  operation files (`AlignmentExtraOps`, `CadExtraOps`, `DataOps`, `NetworkEditOps`, `PropertyOps`, `ProvenanceOps`,
  `TinOps`, `PlanProductionRead`). Their live tests pass; that is not a code review.

## Findings

### High

**H-1 A remote client could read any drawing or workbook on the PC** (confirmed in code) -
`server/chatgpt_tunnel.py`, `server/server.py` `_dispatch`
- Wrong: the tunnel starts the server with `--read-only`, which removes edits but keeps every read. Six read-side
  actions take a file path: `inspect_file`, `list_entities` (`path`), `sewergems_check`, `watergems_check`,
  `model_compare`, `pp_sheets_plan` (`template`). Without `policy.json` (the default) the file policy allows any
  folder. A client on the PC acts as its user; a cloud chat does not, and a prompt injected into that chat could ask
  for other projects' drawings and take the content away.
- Fix: new `--remote` flag, passed by the tunnel. In remote mode a request that names a file is refused unless
  `policy.json` sets `allowedRoots`; with a policy, the existing checks on both sides enforce the folders. The open
  drawing stays readable. The scan covers file parameters inside edit operations too, should `--remote` ever be used
  without `--read-only`.
- Residual: the policy compares paths as written on the plugin side (junctions inside an allowed root), as before.

### Medium

**M-1 A mistyped option was ignored, so the server started with more rights than asked** (confirmed, tested) -
`server/server.py` `__main__`
- Wrong: `parse_known_args` plus "Ignoring unknown arguments". `--readonly` instead of `--read-only` printed a line on
  stderr and started the full read-write server. The lenient parsing exists for a stale positional `server.py` path
  in a client config.
- Fix: anything unknown that starts with `-` stops the server with exit code 2; positional leftovers are still
  ignored.

**M-2 An edit that could not get the drawing's lock became a final error** (code path confirmed; the trigger was not
reproduced live) - `plugin/Edit/EditEngine.cs`
- Wrong: the bridge's work is pumped while the user is inside a command or a dialog. `doc.LockDocument()` can throw
  there. The exception left `RunExclusive` as a bare AutoCAD status, and the ledger recorded it as a non-retryable
  error although nothing had run.
- Fix: `LockForEdit` turns it into `EditBusyException`: a message that says what to do, `retryable: true`, same
  `request_id` usable again. No change when Civil 3D is idle.

### Low, not changed

| Item | Note |
|---|---|
| `Audit.Write` swallows every failure | An unwritable audit log (disk full, file locked) lets edits go unrecorded with no sign. Remember the last failure and show it in `get_edit_permission` and MCPSTATUS. |
| Tool annotations | `openWorldHint=True` on tools that only reach the local Civil 3D; the read-only tool includes `show_objects` (changes view and selection) and `diagnose_save` (writes a temporary copy). Some clients confirm or trust by these hints. |
| `civil3d://drawing` resource | Gives the drawing's full local path and a fresh edit request ID, also to a remote client. |
| `client_config._backup` | A new `.bak-<random>` beside each client config on every install; they accumulate. |
| Tool description | 32.6 KB in `standard` mode (43.7 KB at 0.23), 11.4 KB for the read tool. |
| `command_run` | Runs after the reply, so the next edit can run before it; the receipt says so. |

Still open from the first pass: no time limit on the layer-name regex; edit ledger stops at 8,192 edits per session;
two instances starting at once; `network_interference` keeps every hit before `limit`.

## Redundancies and cleanup (behaviour-preserving, not applied)

- `_dispatch` repeats the same four-line "needs a write-enabled tool" block for each import action; a table of
  `{action: handler}` for `IMPORT_ACTIONS` would also keep it in step with `catalog.IMPORT_ACTIONS`.
- The busy message exists in `EditRequests`, `EditEngine` and now `LockForEdit`.
- First-pass items still stand: the path-and-extension check written five times, the overwrite check four times,
  duplicated network helpers in `GravityRead` / `PressureRead`.

## Patch

Changed: `server/server.py`, `server/chatgpt_tunnel.py`, `plugin/Edit/EditEngine.cs`, `tests/policy_test.py`,
`CHANGELOG.md`. New: `docs/AUDIT_0.26.md`.

To release: `build.bat`, `run_v026.bat`, `build_package.bat`, then commit and push. If the tunnel is used, create
`%LOCALAPPDATA%\C3dMcpBridge\policy.json` with the project folders first; without it ChatGPT can no longer open
drawings or workbooks by path.
