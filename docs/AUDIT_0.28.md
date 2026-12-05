# Code audit, third pass (v0.28.0, MCP protocol focus) and its fixes

5 Dec 2026. Tree audited: GitHub `main` at v0.28.0 (`83c275b`); the laptop working tree held the same source. The
old ChatGPT copy (`Desktop\CIVIL 3D MCP - ChatGPT`) was not audited: the folder is not reachable from the audit session
and HANDOFF marks it "do not use as source".

## Executive summary

**Verdict on v0.28.0 as released: not fit to stay released. One Critical defect stops the whole MCP server, and it is
in the shipped exe.** One High defect in the new 0.28 quantity code can replace a user's file.

**State after the fixes: every finding of this pass that can be settled in code is fixed in source. The server part is
tested; the plugin part is built on the laptop (0 errors) and passed the live suites on 5 Dec 2026 (see "Live
results").**

| # | Severity | Finding | State |
|---|---|---|---|
| C-1 | Critical | A client cancelling a call (`notifications/cancelled`) ends the server process | Fixed, tested |
| H-1 | High | `quantity_report` and `corridor_transitions_set export_csv` write files inside the transaction: on dry runs, on rolled-back batches, over existing files (a report could replace a .dwg) | Fixed, passed live |
| M-1 | Medium | Unknown parameter names are ignored, and optional text of the wrong type counts as absent | Fixed: names in the server (tested), value types in the plugin (passed live, importers included) |
| M-2 | Medium | Dependencies are version ranges, not a lock; the stated minimum SDK does not start | Fixed, tested |
| M-3 | Medium | Context cost: 38 KB tool description, replies pretty-printed (1.7 to 2.3 times larger) | Replies fixed, tested. Description: an index by default after 0.28.1, 13 KB (tested offline, not checked in a client) |
| L-1 .. L-9 | Low | See the table | Fixed: L-1, L-2, L-3, L-4, L-8, L-9. L-7 settled live (no defect). Open: L-5 (by design), L-6 |

No defect found in: the handshake, stdout framing (no stray output on stdout), request-ID and token handling of the
bridge, the edit ledger (no double execution), the drawing target binding, the command allowlist, the file policy
checks at their call sites, catalogue against plugin (94 reads, 206 operations, no mismatch).

**What was verified by running**
- Raw JSON-RPC over stdio against the released `server.py` with a stand-in bridge: handshake, `tools/list`, resources,
  12 `tools/call` variants, malformed input, progress, concurrency, cancellation, shutdown. Repeated on the fixed tree.
- C-1 reproduced on MCP SDK 1.30.0 with anyio 4.15.1 and pydantic 2.14.1 (the versions in the laptop's build
  environment, `server\.venv`), and on SDK 1.23.3. Gone on both after the fix.
- Fixed tree: `tests\smoke_test.py` ALL OK on three environments: the lock file's versions, the newest versions the
  ranges allow, and SDK 1.23.3. It includes new tests for cancelled calls, parameter names and the lock file.
- Plugin: type-check against the Civil 3D 2027 and 2025 assemblies, 0 errors; 2024, only the known `SwapPartSize`
  error. Same result before and after the fixes.
- Laptop `build.bat` and the live suites: done afterwards (see "Live results").
- **Not done:** the tunnel with OpenAI's real `tunnel-client`, any real MCP client (Claude Desktop, Codex, ChatGPT).

**What was read**
- In full: `server.py`, `bridge_client.py`, `filepolicy.py`, `chatgpt_tunnel.py`, `client_config.py`, `qa.py`;
  `BridgeServer.cs`, `EditRequests.cs`, `MainThread.cs`, `DrawingTarget.cs`, `WriteGate.cs`, `Audit.cs`, `Plugin.cs`,
  `EditEngine.cs`, `J.cs`, `FilePolicy.cs`, `Registry.cs`, `CommandOps.cs`.
- In part: `CorridorQtoOps.cs` (transitions, baseline, pay items, quantity report), `EditContext.cs`, the rendering
  part of `catalog.py`, the network walk and `build()` of `sewergems.py`, the export code of `GeometryOps.cs`,
  `ModelOps.cs`, `DocumentOps.cs`, the layer operations of `ObjectOps.cs`.
- By script: catalogue against the plugin's registrations; every `NeedFullPath` / `FilePolicy` call site against the
  server's file-parameter list; every parameter name each handler reads, followed through the helpers it calls, against
  the catalogue (now `tests\params_test.py`); the parameter names of 202 of the 206 operations and of 394 read calls
  in the test scripts against the names the server accepts (none refused).
- **Not read:** the other 30 files of `plugin/Edit` and all 18 of `plugin/Read` (including `SheetNetworkOps.cs`,
  `V028Read.cs`), `watergems.py`, `sheets.py`, `model_compare.py`, most of `sewergems.py`, the installer scripts beyond
  a search, the live tests. Their tests pass; that is not a code review.

## Findings

### Critical

**C-1 A cancelled call stops the server** (confirmed, reproduced, fixed)
- Category and location: MCP lifecycle, cancellation. `server/server.py`, `_off_loop` and `drawing_resource`.
- What was wrong: when a client sends `notifications/cancelled` for a running request, the SDK answers that request
  itself ("Request cancelled") and expects the handler to end with the cancellation exception. `_off_loop` keeps the
  worker thread attached on purpose (an edit is never abandoned), then returned the worker's result, or raised the
  worker's own `BridgeError` for an abandoned read. No await after the worker blocks, so the pending cancellation was
  never delivered. The SDK then answered the same request a second time, hit
  `AssertionError: Request already responded to`, and its task group ended the process with exit code 1.
  The same happened for a cancelled `resources/read` of `civil3d://drawing`.
- Effect: every tool disappears from the client until it restarts the server. An edit already sent to Civil 3D still
  completes there, so the user sees a dead server and a changed drawing. The ledger prevents a second execution; the
  outcome is still readable with `get_edit_status` after the restart. Clients send this notification when the user
  stops a response; the TypeScript client SDK, as far as I know, also sends it when a request times out, which is the
  case of an edit waiting for the permission dialog. Not checked against a specific client here.
- Why the tests missed it: `cancellation_barrier` calls `_off_loop` directly under a plain cancel scope; nothing sent
  `notifications/cancelled` through the real stdio session.
- Fix: after the worker has finished, `await anyio.lowlevel.checkpoint_if_cancelled()`, so a cancelled call ends with
  the cancellation and an uncancelled one is unchanged. `drawing_resource` goes through `_off_loop`. New test
  `cancelled_calls_keep_the_server` in `tests/smoke_test.py` (read, edit, resource read over raw stdio); it fails on
  the released server.

### High

**H-1 Two 0.28 operations wrote files outside the edit's rules** (confirmed in code, fixed, not run live)
- Category and location: control flow, file safety. `plugin/Edit/CorridorQtoOps.cs`: `CorridorTransitionsSet`
  (`export_csv`) and `QuantityReport`.
- What was wrong: both called the Civil 3D export while the batch's transaction was still open. Every older export
  (`points_export`, `surface_solids`, `plot_pdf`, `publish_pdf`, `drawing_save`) validates first and writes in
  `AfterCommit`. So the file was written on a **dry run**, and stayed when a later operation failed and the receipt
  said "Nothing was changed". Neither checked for an existing file, and `quantity_report` accepted any extension the
  file policy does not block: `path: "D:\\Job\\model.dwg"` replaces a drawing that is not open with an HTML report.
- Fix: both validate, call the existing `DocumentOps.CheckWritable` (folder exists, `overwrite: true` to replace), and
  write in `AfterCommit`. `quantity_report` accepts .html, .htm, .xml, .txt, .csv only. The catalogue has the new
  `overwrite?` parameter. Behaviour change: the receipt of `quantity_report` no longer has `bytes` (the file does not
  exist yet when the receipt is built).
- Open: the export after the commit reopens the corridor for read; whether `ExportTransitions` accepts that is an API
  fact only the live test shows (`run_v028.bat`, "transitions export CSV").

### Medium

**M-1 Unknown parameters were ignored; optional text of the wrong type counted as absent** (tool level tested;
operation level confirmed in code; fixed)
- Location: tool level, FastMCP's argument model; operation level, `plugin/Core/J.cs` `StrParam` and `IntParam`, and
  `EditEngine.RunExclusive`, which passes each operation to its handler without looking at its keys.
- What was wrong: `{"action": "list_layers", "bogus": 1}` succeeded (tested). So did a call that put `target` or a
  filter beside `action` instead of inside `params`: the read then ran on the active drawing without the binding the
  client asked for. Inside an operation, `{"op": "layer_create", "name": "X", "colour": 1}` created the layer without
  the colour and reported `created: true`; `"layer": 5` fell back to the current layer. A dry run reported the same
  success.
- Fix, names (server, tested): `_dispatch` refuses a parameter name the action or operation does not have, with the
  nearest accepted name ("unknown parameter 'colour' (did you mean 'color'?)") and the accepted list. Accepted =
  the catalogue entry plus `catalog.UNADVERTISED_PARAMS`: 98 names the plugin reads but the catalogue does not
  advertise (source tags on 25 drawing operations, a few legacy options), found by following every handler's
  parameters through the plugin sources. `tests\params_test.py` repeats that analysis and fails when the plugin reads
  a name the server would refuse. A check accepts its import's parameters (clients send the same object to both).
  Arguments beside `action` / `params` are refused by the tool's argument model. `C3D_MCP_LENIENT=1` turns the name
  checks off.
- Fix, value types (plugin, compiles, not live-tested): `StrParam` refuses a present value that is not text, and
  `IntParam` one that is not a number. The three parameters that take text or another kind (`page`, `hatch_type`,
  `mask_color`) read through the new `TextOrNull`.
- Risk to check live: an operation built by the importers that passes a number where the plugin reads text would now
  fail with "'x' must be text". None was found by reading (labels are converted with `str`), but only
  `run_sewergems.bat`, `run_watergems.bat` and `run_pp_sheets.bat` prove it.

**M-2 The build took whatever versions pip resolved that day** (confirmed, fixed)
- Location: `server/requirements.txt`, `build_package.bat`, `setup_server.bat`.
- What was wrong: `mcp[cli]>=1.19,<2` with `pydantic>=2.11,<3`. SDK 1.19.0 with today's pydantic (2.14.4) does not
  import (`ImportError: eval_type_backport`), so the minimum that `_require_sdk` guarded was not a working
  configuration. The exe was built from an unpinned install.
- Fix: new `server/requirements.lock` with the exact versions of the build environment that produced v0.28.0 (48
  packages; it installs cleanly in a fresh environment and the suite passes on it). Both batch files install from it,
  and `build_package.bat` writes the SDK versions into its log. The minimum is now the oldest SDK the suite was run on
  (1.23: `MIN_SDK`, `requirements.txt`, the guard's test). No hashes in the lock file: add them if the package is ever
  built on a machine you do not control.

**M-3 Context cost of every session and every reply** (measured; replies fixed)
- Location: `catalog.tool_description`, FastMCP's result conversion.
- What was wrong: results went out as JSON with a 2-space indent: 1.66 times the compact size for a 500-layer list,
  2.31 times for a 2,000-point coordinate list. The `civil3d` tool description is 38,260 bytes (32.6 KB at 0.26).
- Fix: tools return compact JSON text (`_reply` / `_text`); failure receipts too.
- Description, in 0.28.1: left as it was, because a thinner default changes how well each client picks parameters.
- Description, after 0.28.1 (decided by Mohamed, 5 Dec): the default is an index, 13,282 bytes (65 % less): each
  entry's name and required parameters, `...` where it has optional ones, no summaries. The description tells the
  client to call `help` before the first use and not to guess, the method the Revit and CSI servers use; M-1 makes it
  safe, since a guessed parameter name is now refused with the accepted list. `help` also takes a `[group title]` and
  returns what each entry of the group does. `C3D_MCP_STANDARD=1` restores the 38 KB form; compact (7.7 KB) and full
  (68 KB) are unchanged. Offline suite ALL OK. Still open: the check in Claude Desktop, Codex and ChatGPT.

### Low

| # | Item | Location | State |
|---|---|---|---|
| L-1 | `serverInfo.version` was the SDK's version ("1.30.0") | `server.py` `create_server` | **Fixed**: `__version__`, checked against `BridgeInfo.cs` by the smoke test. FastMCP 1.x has no version argument, so it is set on the low-level server object (guarded). |
| L-2 | Remote file guard did not know `import_csv`, `export_csv`, `categorization`, `stylesheet` (0.28) | `server.py` `FILE_PARAMS` | **Fixed**, plus a test that compares the list with the plugin sources. It was latent: only with `--remote` without `--read-only` and no `policy.json`. |
| L-3 | `corridor_transitions_set` with `replace: true` alone dropped the sets and was then refused as "give sets, remove, ..." | `CorridorQtoOps.cs` | **Fixed**. |
| L-4 | INFO log on stderr for every request (33.5 KB for 35 requests) | `FastMCP("civil3d")` | **Fixed**: `log_level="WARNING"`. |
| L-5 | The server stays alive after the client disconnects while an edit is in Civil 3D (observed: 7 s for an 8 s edit; bound is `EDIT_TIMEOUT`, 630 s) | `_off_loop` | Open, by design: the edit's outcome is awaited. `install.bat`'s server copy can fail during that time; it already says to retry. |
| L-6 | 26 calls of members the 2027 API marks obsolete (`ProfilePVI.Station` x11, `Catchment.GetFlowPath`, `Part.AddToSectionView`, `Table.CanDeleteRows`, ...) | compiler warnings CS0618 | Open. They work in all three releases. Each replacement changes what is read or written and has to be proven live in 2024, 2025 and 2027; not something to change blind. |
| L-7 | Pay items: whether `QTOUtility.OpenPayItemFile`, `AddPayItemId`, `DeletePayItemIds` are undone by a rollback or a dry run cannot be told from the code | `CorridorQtoOps.cs` `PayItemsSet` | **Settled live**: a dry run keeps neither the id nor the file (`tests/run_payitem_dryrun.bat`). |
| L-8 | The plugin's file policy compared paths as written: an 8.3 short name (`C3DMCP~1`) stepped around the bridge folder | `FilePolicy.cs` | **Fixed**: paths containing `~` are expanded with `GetLongPathName` before the comparison. Compiles; Windows-only code, not run here. Junctions remain the documented limitation. |
| L-9 | A missing key in a plugin reply left the server as a bare `KeyError` (`_help`; `sewergems.build`, where the "core applied" receipt was lost) | `server.py`, `sewergems.py` | **Fixed**. |

Inherited from the SDK (seen again, no action in this code; M1 / M2 of `docs/MCP_PROTOCOL_AUDIT.log`): unparseable
input is answered with a `notifications/message` instead of a JSON-RPC parse error; `prompts` is advertised with no
prompts; a request with `id: null` gets no answer; an unknown resource returns error code 0.

Still open from earlier passes (seen in the code again, not part of this pass): `Audit.Write` swallows failures;
`openWorldHint` and the read-only tool's `show_objects` / `diagnose_save`; `civil3d://drawing` gives the local path to
a remote client; `.bak-*` files accumulate; ledger cap 8,192; no time limit on the layer-name regex.

## Redundancies and cleanup

Applied (behaviour-preserving):
- `_dispatch`: the four "needs a write-enabled tool" blocks and the per-action branches are one table of handlers.
- One busy message (`EditRequests.BusyMessage`) instead of two copies.
- Limits: `MAX_OPERATIONS` and `MAX_REQUEST_BYTES` in `bridge_client.py` replace the literals in `server.py`,
  `sewergems.py` and `watergems.py`.

Not applied:
- Output-file checks: `points_export`, `surface_solids` and `publish_pdf` each repeat the overwrite and folder test
  inline although `DocumentOps.CheckWritable` exists. One `J.NeedOutputPath(p, name, op, extensions)` would cover path,
  extension, folder and overwrite. Left alone: those three are live-tested as they are.
- `server._remote` is a module global set by `create_server`; a second server in the same process changes the first.
- `server.py` holds CLI parsing, tool wiring, the remote guard and result shaping in one module.

## Changed files

Server: `server/server.py`, `catalog.py`, `bridge_client.py`, `sewergems.py`, `watergems.py`, `requirements.txt`,
new `requirements.lock`. Plugin: `Core/J.cs`, `Core/FilePolicy.cs`, `Edit/CorridorQtoOps.cs`, `Edit/DocumentOps.cs`,
`Edit/EditEngine.cs`, `Edit/CadOps.cs`, `Edit/StyleEditOps.cs`, `Edit/TextLabelOps.cs`. Tests: `smoke_test.py`,
`policy_test.py`, new `params_test.py`. Also `build_package.bat`, `setup_server.bat`, `README.md`, `CHANGELOG.md`,
`docs/ACTIONS.md` (regenerated), this file. Released as 0.28.1.

## Live results (5 Dec 2026)

Laptop `build.bat`: 0 errors (2024, 2025, 2027). Civil 3D 2027, new metric drawings after MCPALLOW:
- `run_v028.bat` 95 / 95: H-1 (transitions CSV and quantity report written after the commit; `ExportTransitions`
  accepts the corridor reopened for read) and L-3.
- `run_v027.bat` 130 / 130; `run_sewergems.bat`, `run_watergems.bat` ALL PASS: no importer passes a number where the
  plugin now requires text (M-1 risk closed).
- `run_pp_sheets.bat` first 15 / 17: the sheet label was not rewritten. Not caused by this audit: `sheets.py` matched
  the copied label within 5 mm of the template's position and the right-aligned label sat 8.4 mm away in this Civil 3D
  profile. Fixed in `server/sheets.py` (a unique text of that layer and content is matched wherever it sits); then ALL
  PASS.
- L-7 (`tests/run_payitem_dryrun.bat`): the pay item id added in a dry run is gone afterwards and the open pay item
  file is unchanged. No undo hook needed.

## To release

1. `build.bat` (2024 / 2025 / 2027): 0 errors expected.
2. Live, in a new metric DrawingN after MCPALLOW: `run_v028.bat` (H-1, L-3), `run_v027.bat` (text label and style
   operations touched by M-1), `run_sewergems.bat`, `run_watergems.bat`, `run_pp_sheets.bat` (importers against the
   stricter value types).
3. L-7 check: dry-run `pay_items_set`, then `get_pay_items`.
4. `build_package.bat`, install, then version, commit and push.

C-1, M-2, M-3 and the name part of M-1 are server-only: `build_package.bat` alone gives a fixed exe if the plugin part
is to wait. The released plugin (0.28.0) works with the fixed server.
