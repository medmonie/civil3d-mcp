# Changelog

## 0.33.0

Assemblies, subassembly parameters and the first finds of the 0.32 API scan (every member checked in the 2024, 2025
and 2027 DLLs; report in research/api-scan-0.32):

- **`assembly_import`**: an assembly from another drawing (.dwg / .dwt, read without opening it) or a tool catalog
  (.atc item), e.g. the office's standard road assemblies.
- **`assembly_edit`**: remove, replace, insert (after / before / attached to a subassembly, or at the baseline) and
  mirror subassemblies, and set subassembly parameters (lane width, slopes, curb sizes) through
  Subassembly.ParamsDouble / Long / Bool / String; `rebuild_corridors` rebuilds the corridors that use it.
- **`list_assemblies`** `parameters: true` lists each subassembly's parameters (key, name, type, value); `assembly` filters.
- **`corridor_overrides_set`**: override subassembly parameters at chosen frequency stations (or a station range) and
  clear overrides (AppliedSubassembly parameters); **`get_corridor_parameters`** reads them at a station (value,
  design value, overridden).
- **`surface_set`**: build options (maximum triangle length, maximum angle between TIN lines, elevations excluded
  below / above, crossing breaklines), auto-rebuild, lock; read back before / after.
- **`corridor_region_edit` frequency**: target curves, mid-ordinate distances, curve options and the "at geometry /
  high-low / superelevation / offset target" switches.
- **`corridor_surface_set`**: remove link and feature-line codes, add link codes (as breaklines), breakline on / off
  per link code, surface style, overhang correction.
- **`property_set`** takes text values and more settings: section view ranges, gravity and pressure network name
  templates and layers, surface auto-rebuild / lock, sample line lock to station, alignment and profile design checks.
- **`read_batch`**: up to 20 reads in one call (one round trip for the reads a task starts with).

## 0.32.0

COGO points in bulk and the first finds of the 0.31 API scan (all members checked in the 2024, 2025 and 2027 DLLs):

- **`cogo_points_edit`**: one set of values for many points (numbers / ranges, a point group, or all) through
  CogoPointCollection's collection setters: elevation (value, offset, or from a surface), raw description, description
  format, style, label style, marker / label rotation, scale, lock, tooltips; per point in the same transaction: layer,
  label visible / pinned, re-apply description keys, reset labels, clear label overrides. Points Civil 3D could not
  change (outside the surface, locked) are listed.
- **`points_renumber`**: by offset, start / step or an explicit map; shifts and swaps inside the selection work
  (through free numbers above the highest); a number held outside the selection is refused, or `on_conflict: next`.
- **`cogo_points_add`**: explicit `number`, `style`, `label_style`, `layer`, and `point_group` (its include list
  takes the new numbers; created if missing).
- **`list_cogo_points`**: filters `numbers`, `point_group`, `description` (wildcards), `window`; `fields: full`
  (full description, layer, styles own / in effect, lock, rotations, label state, grid, latitude / longitude,
  primary group, survey flag).
- **`point_group_set`**: rename, description, UDP classification, elevation and raw description overrides (on / off),
  style overrides (on / off).
- **Description keys**: `description_key_create` takes the scale and rotation parameters; `description_key_delete`,
  `description_key_order` (key set search order).
- **`surface_tin_edit`**: several added vertices go in one AddVertices operation and elevations set to one value in
  one SetVerticesElevation operation (one definition entry instead of one per vertex); `set_inside` + `set_elevation`
  flattens every vertex inside a polygon.
- **`udp_set`** finds points by number directly (it scanned every point for each number).
- **`corridor_rebuild all: true`**: CorridorCollection.RebuildAll.
- **`get_surface_volume polygon`** (+ `datum`): cut / fill / net inside a polygon (Surface.GetBoundedVolumes).
- **`sample_surface slope: true`**: slope (%) and direction at each point.
- **`parts_set`**: reference surface / alignment, description and design rules re-applied for many gravity parts.
- **`network_cover_check`** (read): pipes below a minimum or above a maximum cover, with the points and amounts.
- **List forms**: `attribute_set` takes `handles` or `block` (every reference in model space and on layouts),
  `layer_set` takes `names` (wildcards), `object_set` takes `names`.
- **build_package.bat**: the source zip is made with git archive (only the repo's committed files); it used to copy
  everything in the folder, including local folders (71 MB instead of 0.9 MB).
- Live test: `tests\run_v032.bat`.

## 0.31.0

Audit of 0.31 (18 Dec 2026, docs in the project's AUDIT_0.31.md), fixed before release:

- **Blocks cannot be made to contain themselves.** `block_replace` (with `from`, nested references included) and
  `block_insert` with `in_block` refuse a change that would put a block inside itself directly or through nesting
  (AutoCAD's INSERT refuses it; the API did not, and the drawing then hung or crashed on regen or save).
- **Command-line scripts start with two cancels** (`nwc_export`, `autocad_export`, `xref_attach` of a Civil 3D drawing,
  `command_run`): a command left open in Civil 3D is ended instead of receiving the script's lines as answers.
- **An export no longer deletes the previous file first.** `nwc_export` / `autocad_export` move it to
  `<name>.mcp-previous` and put it back unless the command wrote a new file; `etransmit` builds the zip under a
  temporary name and replaces the old one in one step.
- **stdout is the protocol stream only.** The server gives the MCP SDK its own stdin / stdout streams and points
  `sys.stdout` at stderr while it serves, so a stray `print()` cannot split a JSON-RPC frame (reproduced before the fix).
- `limit`-style whole numbers: a fraction is refused and a very large number is clamped (it silently meant the default).
- `"target": null` on a read means no target (it was refused as a missing target).

File exchange: the export and import formats asked for after the API review of export file types (research
note docs/EXPORT_FORMATS_0.30.md). Every file is written through the API after the batch commits, with no dialog, so a dry
run or a rolled-back batch writes nothing. Not yet run live in Civil 3D: the live suites and a type-check against the
2024 / 2025 / 2027 DLLs come next.

- **`drawing_save`: older releases and a selection.** `version` writes DWG / DXF as 2013, 2010, 2007, 2004, 2000 (and
  R12 for DXF) through `SaveAs` / `DxfOut`; `handles` (+ `base_point`) writes only those model-space objects to a new
  DWG or DXF (`Database.Wblock(ids, basePoint)`, like WBLOCK); `precision` sets the DXF decimals. Older releases keep
  Civil 3D objects as proxies (warned).
- **`landxml_export`** (roadmap #11): LandXML 1.2 written by the plugin, because Civil 3D's Export to LandXML is a
  dialog with no API or command-line form (so the command runner could not have unblocked it). TIN surfaces (points
  and faces), alignments (lines, curves with centre and PI, clothoid spirals), their profiles (design profiles as
  PVIs with parabolic / asymmetric / circular curves, surface profiles as station-elevation lists), gravity pipe
  networks (structures with rim, sump and one invert per connected pipe, pipes with diameter, thickness, slope and
  flow direction) and COGO points (all, or a point group). Units follow the drawing.
- **`landxml_import`**: TIN surfaces (Civil 3D's `CreateFromLandXML`), alignments rebuilt from the file's geometry as
  tangents through the PIs with free curves and spirals (the PI of a curve run is the intersection of its tangents),
  their design profiles and COGO points. Compound curves, an alignment that starts or ends on a curve, surface
  profiles and pipe networks are reported as warnings; the alignment's length is compared with the file's.
- **CSV:** `table_export` writes an AutoCAD table to CSV (UTF-8 with BOM, merged cells written once); `draw_table`
  takes `csv` (and `delimiter`) to draw a table from a CSV file.
- **DWF:** `publish_dwf` publishes layouts into one multi-sheet DWF or DWFx (same Publish path as `publish_pdf`);
  `underlay_attach` attaches a DWF / DWFx sheet as an underlay (`page` is the sheet name).
- **`drawing_import`**: another DWG or DXF's model space copied into this drawing's model space as plain objects
  (optionally moved and put on one layer). `block_import` still brings a file in as one block.
- **Shapefile:** `shapefile_export` (points, polylines or polygons; by handles, layers or everything) and
  `shapefile_import` (features to a layer, attributes as object data) through the Map 3D import / export API inside
  Civil 3D. The Map API is reached by reflection, so the build needs no new DLL and a Civil 3D without Map 3D gets a
  clear error. Both run after the commit; an import is undone with UNDO, not by the batch.
- **Images: `view_snapshot`** (read) returns a PNG of a model-space window, of objects, of the model extents or of a
  layout as an MCP image, so the AI client can look at what it drew; **`plot_image`** (edit) writes the same as a PNG /
  JPG file. Both plot with AutoCAD's PublishToWeb PNG / JPG plotters (no dialog, no screen grab, no System.Drawing).
- **`etransmit`**: the drawing as it is open, its xrefs (nested ones too), images, PDF / DWF / DGN underlays, SHX
  fonts, plot style tables and plotter configurations in one .zip, every DWG re-pathed to the package's flat folder,
  optionally saved as an older release, with a transmittal.txt listing files and missing references. Built through
  the API (no `-ETRANSMIT` on the command line, so `command_run` still takes no client text). Data shortcut
  references: the source drawings of the referenced alignments, profiles, surfaces and pipe networks are looked up in
  the current data shortcut project and packed as they are (`include_shortcut_sources`, default true); the receiver
  repairs the references to them. Sources that cannot be found are warned and listed as missing.
- **`surface_export`**: a surface to a DEM (GeoTIFF, any surface type, Civil 3D's `ExportToDEM` called by name so the
  enum and overloads of each release are matched at run time), or a TIN surface to XYZ points, a binary STL mesh
  (relative to a local origin because STL stores 32-bit floats; faces point up) or a Wavefront OBJ mesh.
- **`autocad_export`**: the drawing as plain AutoCAD through Civil 3D's `-EXPORTTOAUTOCAD` (Civil 3D objects exploded,
  xrefs bound unless `bind_xrefs: false`). **`nwc_export`**: the drawing as a Navisworks cache through NWCOUT, with
  FILEDIA 0 for the run and put back after. Refused with what was found when neither the NWCOUT command nor a
  Navisworks exporter bundle for this release is installed (e.g. only the 2024 exporter). Both are typed on the command
  line after the commit, with a validated, quoted path (full path, file policy, no quotes, semicolons or control
  characters; an existing file needs `overwrite` and is deleted first so the command asks nothing). They finish after
  the reply, so the new read **`file_info`** (exists, bytes, modified) checks the result.
- **Full block editing.** `block_edit` changes an existing definition: rename, base point, description, insert
  units, explodable, uniform scale, and its attribute definitions (add, edit, rename, remove, with position, height,
  style, layer, justification and the invisible / constant / preset / verify / lock-position flags); every reference
  is then synced like ATTSYNC (values kept, renamed tags followed, new attributes at their default). The draw_*
  operations take `in_block` to draw inside a definition, and the entity_* operations edit a definition's entities by
  the handles `list_entities block=...` gives. Every definition touched in a batch has its references, and a dynamic
  block's anonymous copies, refreshed before the commit. `block_define` with `if_exists: replace` redefines a block
  from drawing objects; `block_replace` swaps references to another block keeping position, scale, rotation and
  shared attribute values; `block_delete` deletes definitions (with their references on request); `attribute_set`
  takes `properties` for one reference's attribute look; the read `get_block_definition` reports a definition whole.
- **`xref_attach` of a drawing with Civil 3D objects** goes through Civil 3D's `-XREF` command after the commit (named
  after the file, current space and layer; check with `list_xrefs`): through the API, Civil 3D ran the attach and then
  refused the batch's commit with eNotCurrentDatabase (live runs on 2027). Plain AutoCAD drawings attach through the
  API as before. FILEDIA is 0 while -XREF runs (with FILEDIA 1 it opens the file dialog instead of reading the path)
  and is put back after, also when the attach is cancelled or fails.
- **Fewer "System Variable Changed" notices.** BACKGROUNDPLOT (`plot_pdf`, `publish`, `view_snapshot`, `plot_image`) and
  FILEDIA (`nwc_export`) are in AutoCAD's default SYSVARMONITOR list; they are now changed only when their value differs
  and put back only when changed. `nwc_export` also puts FILEDIA back when NWCOUT is cancelled or fails, where the rest
  of the queued script may not run.
- **The bridge stays reachable without MCPSTATUS.** It already started with Civil 3D, but if `bridge.json` was missing
  or pointed to an earlier Civil 3D that crashed, hung on exit or stopped answering, MCP clients got "Civil 3D is not
  reachable" until MCPSTATUS was typed. A watchdog now checks every 3 s and re-registers this instance when nobody
  healthy holds the target (a live owner whose port has not accepted a connection for two checks counts as unhealthy).
  It never takes over from another Civil 3D that still answers, so a second instance still needs MCPSTATUS, as before.
  The start-up status line is now printed on the first drawing's command line (at start-up no drawing was open, so it
  went nowhere), and the UI context is captured on the first idle tick if Initialize ran before it existed.

## 0.30.0

Three patches from Noor Anter (T&I), reviewed and merged with changes.

- **`list_entities` gives the area and centroid of closed polylines** (`areaCentroid`), and of open ones whose ends are
  within 0.05 drawing units. The sums are taken about the first vertex: on raw map coordinates (about 677 000,
  815 000) the centroid was off by metres. Arc edges are exact (each adds or removes its circular segment), instead of
  being taken as chords as in the patch; checked against a densified outline on 400 random shapes, both directions,
  worst 1.5e-6 m.
- **`profile_view_bands` with `band_set`: imported vertical-geometry rows draw their labels.** Found live on Civil 3D
  2027 with "Profile Data with Geometry and Superelevation": the import turns ShowLabels off on rows where the band
  set has it on, and a vertical-geometry row still draws nothing after ShowLabels is set back, until it is added again.
  Both are now done: every imported row gets the band set's show-labels back (`labelsRestored`), and the rows from the
  first vertical-geometry row to the end are removed and added again in order (`verticalGeometryRowsReadded`), each
  with its style, profiles, data source, gap and label settings. The patch re-added only vertical-geometry rows at the
  end of the list, so this set (vertical geometry in the middle) was not fixed; reordering with Swap fails in Civil 3D.
  `readd_vertical_geometry: false` turns the re-adding off. `get_style` on a band set and the `bands` result now report
  `showLabels`, `labelStart` and `labelEnd` per row. Checked on screen: the band labels draw.
- **A network path outside `policy.json` is refused before the server is contacted.** With `allowedRoots`, a
  `\\server\share` path whose share no root names is now refused as written, before short names are expanded
  (plugin) or the path is resolved (server, `filepolicy.py`): both asked the server about the folder, so Windows signed
  in to it first. Applies to every operation that takes a path. Without `policy.json` network paths are still allowed
  (the patch refused them by default; kept as before, as decided).

Gemini's audit and Gemini client support (8 Dec 2026), reviewed and merged with changes. Gemini's own record is
`docs/GEMINI_AUDIT_AND_INTEGRATION_CHANGES.log`; its last section lists what was changed on review.

- **Gemini CLI, Gemini Code Assist and Google Antigravity are set up by the installer**, like Claude Desktop and Codex:
  `~/.gemini/settings.json` (or `%GEMINI_CLI_HOME%\.gemini\settings.json`) and, when the folders exist, Antigravity's
  `~/.gemini/config/mcp_config.json` and `~/.gemini/antigravity/mcp_config.json`. The entry gets
  `C3D_MCP_SPLIT = "1"` unless it already sets a value; other servers, settings, `env`, `timeout` and `--read-only`
  are kept, and `uninstall.bat` removes it. `install.bat` also saves `gemini_mcp_config_snippet.json`. The by-hand
  command is `gemini mcp add -s user ...` (without `-s user` Gemini CLI writes into the current folder's project
  file). Not tested with a live Gemini or Antigravity client yet.
- **`pp_sheets_create` refuses `dry_run`.** It was accepted and ignored, so the sheets were made. `pp_sheets_plan` is
  the preview. Actions that only read (`qa_checks`, `model_compare`, `check_layer_names`, `check_default_names`) no
  longer accept `request_id` or `dry_run` either.
- **A retried edit no longer reports a stale `applied: false`.** When a request refused for permission was sent
  again and then failed with an unknown outcome, `get_edit_status` still said `applied: false`; it now says unknown.
- **A new Civil 3D takes over `bridge.json` after a crash even when Windows reused the old process number**: the old
  owner counts as running only if that process is `acad`. The file is written through a uniquely named temporary
  file that is removed if the write fails.
- **File policy.** With `allowedRoots`, a network path that names a server but no share (`\\server\`) is refused
  before the server is contacted (plugin and server). The server's own file check now also refuses alternate data
  streams (`file.xlsx:name`) and `~`, as the plugin does, and recognises the bridge's folder through a short (8.3)
  name or a link. A `--remote` request nested deeper than 8 levels is refused instead of passing unchecked.
- **Imports report a failed after-commit step** (`afterCommitSucceeded: false`) as a failure with the receipt, as
  `edit` and `pp_sheets_create` already did.
- **Sheet and import options are checked**: `plan_margin: 0` is kept (it became 0.1), `max_length`, `row_spacing`,
  `plan_scales`, `first_sheet`, `total_sheets`, `profile_view_gap` and `label_height_mm` are refused when they are
  not numbers of the expected kind; "Is Active?" and "Is Reversed?" cells are read without surrounding spaces.
- `civil3d://help/{topic}` decodes `%5B`, `%20` and similar; `C3D_MCP_SPLIT=TRUE` (any case) is accepted; split-mode
  tools have their own titles (`Civil 3D (edit)`, `Civil 3D (import)`) and `civil3d_read` is marked idempotent;
  `help` with a topic of only commas is refused instead of returning `{}`.
- Tests: the cancelled-call test shuts its stand-in bridge down properly (it crashed Python on Windows), the policy
  test contacts no real server, and both run on Windows and Linux.
- Not taken from the audit: resolving only the roots on the file's own share. A file named through a mapped drive
  (`Z:\jobs\a.xlsx`) resolves to `\\server\share\...` and would no longer match a root written in that form.

Verified for the release (8 Dec 2026): laptop `build.bat` 0 errors for 2024 (net48), 2025 and 2027; live in Civil
3D 2027 `run_noor.bat` 28 / 28 (area and centroid at map coordinates with an arc edge exact to 0.1 mm, band rows),
`run_v026.bat` 40 / 40, `run_v027.bat` 130 / 130; offline suite and ledger audit pass. Not run live: the sheets tests
(`run_sheets.bat`, `run_pp_sheets.bat`, which need the office drawings) and a Gemini CLI or Antigravity session.

## 0.29.0

- **Assembly styles.** `list_styles`, `get_style`, `style_set` and `style_display_set` take kind `assembly`;
  `assembly_create` takes `style?` and `code_set_style?` (looked up before anything is created, so an unknown name
  leaves no assembly behind); `object_set kind: assembly` checks the style name instead of passing it to Civil 3D.
- **Alignment label styles.** 14 new style kinds, the styles inside an alignment label set:
  `alignment_major_station_label`, `alignment_minor_station_label`, `alignment_geometry_point_label`,
  `alignment_station_equation_label`, `alignment_design_speed_label`, `alignment_superelevation_label`,
  `alignment_cant_label`, `alignment_station_offset_label`, `alignment_line_label`, `alignment_curve_label`,
  `alignment_spiral_label`, `alignment_tangent_intersection_label`, `alignment_pi_label`,
  `alignment_vertical_geometry_point_label`. They work with `list_styles`, `get_style`, `label_style_edit` and the
  other style operations.
- **Dragged state and leader of label styles.** `label_style_edit` takes `dragged_state` (display as composed or
  stacked text, leader attachment and justification, border and border type, background mask, gap, text height,
  maximum text width in mm, colour, linetype, lineweight) and `leader` (visible, colour, linetype, lineweight,
  arrowhead size and style, straight or spline). `get_style` on a label style reports both under `dragged`. Unknown
  settings are refused with the accepted list.
- **Every style collection of the API is a style kind (128, was 43).** Drawings from the road department use styles
  the style tools could not reach. Added: profile label styles (`profile_major_station_label`,
  `profile_minor_station_label`, `profile_horizontal_geometry_point_label`, `profile_grade_break_label`,
  `profile_line_label`, `profile_curve_label`), profile view and section view labels (`profile_view_depth_label`,
  `profile_view_station_elevation_label`, `section_view_grade_label`, `section_view_offset_elevation_label`,
  projection labels), the labels of assembly codes used by code set styles (`link_label`, `marker_label`,
  `shape_label`) and general note / line / curve labels, section labels and `section_label_set`, sample line,
  surface, parcel, crossing pipe, catchment, intersection, view frame and match line labels; object and view styles
  (`section`, `section_view_band_set`, `superelevation_view`, `cant_view`, `link`, `shape`, `catchment`,
  `intersection`, `interference`, `match_line`, `view_frame`, `sheet`, `slope_pattern`, `projection`, `grading`,
  `building_site`, `survey_figure`, mass haul); band styles `band_sectional_data`, `band_superelevation`,
  `band_section_data`, `band_section_segments` (also for `band_style_set`); 22 Civil 3D table styles (`table_*`).
  All work with `list_styles`, `get_style`, `style_set`, `style_display_set`, `label_style_edit`,
  `label_style_create`, `style_copy` and `style_transfer`. Type-check 2025 / 2027 clean, 2024 only the known
  `SwapPartSize` reference error. Live test: `tests\run_style_kinds_live.bat`.
- **`get_style` stopped Civil 3D on assembly and intersection styles** (found by the live run of the new kinds):
  reading their display components while the style is open for read ends the Civil 3D 2027 process. `get_style` no
  longer lists them for these two style types and says how to see them: `style_display_set` with `component: "all"`,
  one value and `dry_run: true` (it opens the style for write, where they read fine; checked on both). Found with
  `tests\run_getstyle_probe.bat`, which calls `get_style` on the first style of every kind and logs each call
  before making it.
- Live, Civil 3D 2027 (6 Dec 2026), after the fix: `run_style_kinds_live.bat` 111 / 111 (all 128 kinds list and
  read; 21 label kinds copied and edited; object and view styles toggled with `style_set`; a link style component
  hidden with `style_display_set`), `run_styles_live.bat` 26 / 26; laptop build 0 errors (2024, 2025, 2027).
- Live, Civil 3D 2027 (6 Dec 2026): `tests\run_styles_live.bat` 26 / 26 (assembly and code set style on a new
  assembly, unknown style refused with nothing created, the 14 alignment label kinds listed, dragged state and leader
  set on a major station label style and read back, a point label style too, a dragged station label reports
  `dragged`); regression `run_v027.bat` 130 / 130; laptop build 0 errors (2024, 2025, 2027).
- Live, Civil 3D 2027 (6 Dec 2026), point table styles for the road department: `list_styles table_point` lists
  "PNEZD format" and "Latitude and Longitude"; `style_copy` to "PNEZD RD-01", then `style_set` of `title` and
  `title_unformatted` to "RD-01", both read back. Creating a point table is not in the Civil 3D .NET API.
  Package build (`build_package.bat`) RESULT=OK.

## 0.28.3

- **`help` gives every parameter a description.** 554 of the 1,638 parameters in the catalogue had none (`help` for
  `pressure_pipe_run` returned `"network": ""`, `"size": ""`); with the index description (0.28.2) help is the only
  place a client learns a parameter. An empty description is now filled with what the add-in reads: text, number,
  true or false, a point, a list, the allowed words of a choice, a whole-number range, or what the name must refer to
  ("name of an existing alignment", "name of an existing surface style (default: 'Standard', else the first; see
  list_styles)", "handle of an object ..."). The kinds come from the plugin sources (`tools/gen_param_kinds.py` writes
  `server/param_kinds.py`; the smoke test fails when it is out of date); 45 parameters the generator cannot classify
  are written by hand in `catalog.PARAM_NOTES`. `docs/ACTIONS.md` shows them too. Descriptions written in the
  catalogue are unchanged, and so are the tool description sizes.
- `network_interference` accepts `clearance` again, the earlier name of `within`: the add-in still reads it, but since
  0.28.1 the server refused it as unknown. Found by making the source analysis of `tests/params_test.py` read
  expression-bodied handlers in full.
- Server only; the add-in is unchanged. Live check on 0.28.2 (Civil 3D 2027, Drawing1): `ping` reports 0.28.2; help by
  name, by group title and mixed; an unknown read parameter, an unknown operation parameter, `"limit": "5"` and
  `"layer": 5` are each refused with the reason; a line drawn and erased through `edit`.

## 0.28.2

- **The tool description is an index by default: about 13 KB instead of 38 KB** (65 % less in every message). Each
  action and edit operation is listed by name with its required parameters and `...` where it has optional ones; what
  it does and what its parameters mean are read with `help` before the first use.
  The description says so ("do not guess a parameter's name or format"), and since 0.28.1 a guessed name is refused
  with the accepted list instead of being ignored. `C3D_MCP_STANDARD=1` restores the 0.26 - 0.28.1 description;
  `C3D_MCP_COMPACT` and `C3D_MCP_FULL` are unchanged.
- `help` takes a group title as topic (`[Pressure networks]`, with or without brackets, read and edit groups of that
  title together): what each entry of the group does, without parameters. Titles and names can be mixed, comma-separated.
  An unknown topic is answered with the list of group titles.
- Server only; the plugin is unchanged apart from its version. Offline suite ALL OK. Live, 5 Dec 2026:
  `tests\run_index_live.bat` 13 / 13: the real stdio server against Civil 3D 2027 (index description of 13,282 bytes,
  `help` by group title and by name, unknown names refused with the nearest accepted one, a dry-run edit through the
  server leaving the drawing unchanged); laptop build 0 errors, package RESULT=OK. **Not checked in a client** (Claude
  Desktop, Codex, ChatGPT): whether each one calls `help` before the first use as reliably as with the larger
  description.

## 0.28.1 (audit of 0.28.0, `docs/AUDIT_0.28.md`)

Server (offline suite ALL OK on the locked versions, on the newest allowed ones and on MCP SDK 1.23.3):
- **Server stopped when a client cancelled a call.** `notifications/cancelled` for a running read, edit or
  `civil3d://drawing` read ended the whole server ("Request already responded to", exit code 1): the SDK had answered
  the cancelled request and the handler then returned a result or an ordinary error. The handler now ends with the
  cancellation once its worker has finished. An edit that was already in Civil 3D still completes there; its outcome is
  in the ledger (`get_edit_status`). New raw-stdio test in `tests/smoke_test.py`.
- **Unknown parameter names are refused** instead of ignored: in an action's `params`, in an edit operation
  (`colour` for `color` used to report success without the colour), in the edit action itself, and beside `action`
  on the tool. The error names the nearest accepted parameter and the accepted list. Accepted names are the catalogue
  entry plus `catalog.UNADVERTISED_PARAMS` (names the add-in reads but the catalogue does not advertise);
  `tests/params_test.py` derives them from the plugin sources. `C3D_MCP_LENIENT=1` restores the old behaviour.
- Replies are compact JSON (no indent): 40 to 57 % smaller in the client's context.
- `server/requirements.lock`: the exact versions of the tested build; `build_package.bat` and `setup_server.bat`
  install from it and the build log names the SDK versions. Oldest accepted MCP SDK is now 1.23 (1.19.0 does not
  import with pydantic 2.14).
- `initialize` reports the release as `serverInfo.version` (it was the SDK's version); the SDK's per-request INFO
  log on stderr is off; a plugin reply without an expected field no longer loses the import's receipt.
- Remote file guard: `import_csv`, `export_csv`, `categorization`, `stylesheet` (0.28) added to the file parameters;
  `tests/policy_test.py` compares the list with the plugin sources.
- Clean-up: one table of local actions in `_dispatch`; `MAX_OPERATIONS` / `MAX_REQUEST_BYTES` in one place.

Plugin (type-check 2025 / 2027 clean, 2024 only the known `SwapPartSize` error; laptop `build.bat` 0 errors). Live on
Civil 3D 2027, 5 Dec 2026: `run_v028.bat` 95 / 95 (the two exports now written after the commit), `run_v027.bat`
130 / 130, `run_sewergems.bat` ALL PASS, `run_watergems.bat` ALL PASS, `run_pp_sheets.bat` ALL PASS after the
`sheets.py` fix below; audit L-7 settled by `tests\run_payitem_dryrun.bat`: a pay item id added in a dry run is not
kept, and the open pay item file stays as it was.
- `corridor_transitions_set` (`export_csv`) and `quantity_report` wrote their file inside the transaction: also on a
  dry run and when the batch rolled back, and over an existing file. Both now write after the commit and need
  `overwrite: true` to replace a file; `quantity_report` accepts report formats only (.html, .htm, .xml, .txt, .csv), so
  it can no longer replace a drawing or a workbook. Its receipt no longer has `bytes`.
- A text parameter given as a number, true/false, a list or an object is refused (`'layer' must be text`); it used
  to count as absent. The same for whole-number read parameters such as `limit`. `page`, `hatch_type` and
  `mask_color`, which take text or a number, are unchanged.
- `corridor_transitions_set` with `replace: true` alone drops the sets (it was refused after doing so).
- File policy: 8.3 short names are expanded before a path is compared with the bridge and protected folders.
- One busy message for the edit engine and the ledger.

Plan and profile sheets (found by the live run, not by the audit):
- `pp_sheets_create` left the template's sheet label ("PLAN/PROFILE ( 01 / 05 )") on every sheet when the copied
  label's insertion point moved more than 5 mm from the template's (right-aligned text measured with another font
  set: 8.4 mm in this profile). A text that is the only one with that layer and content on the sheet is now matched
  wherever it sits; several equal texts are still told apart by position.

## 0.28.0

Corridor and quantity pack (PHASES phase 3) and the network and sheet items of `claude/API_REMAINING_0.27.md` tier 1.
11 new edit operations, 206 in all; 7 new read actions, 94 in all; `point_group_create`, `surface_definition_add` and
`corridor_region_edit` extended. Type-check 2025 / 2027 clean, 2024 only the known `SwapPartSize` reference error. Offline
tests ALL OK. Live on Civil 3D 2027 (laptop build 0 errors, 2024 / 2025 / 2027 deployed): `run_v028.bat` 93 / 93 (first
run 81 / 88), regression `run_v027.bat` 130 / 130. Pay items on a corridor code checked with an id from Civil 3D's
shipped CSI pay item file (`tests\payitem_probe.py`).

Fixed during the live run:
- `profile_hatch_set` remove: enumerating the hatch areas and then removing one crashed Civil 3D natively (SEH); the
  names are now looked up by index.
- `profile_view_overrides_set`: a gravity part set to `draw: false` leaves the view's override list (Civil 3D drops
  it), so it is no longer read back; the result and `get_profile_view_overrides` say so, and `profile_view_add_parts`
  shows it again.
- `pay_items_set` on corridor codes: Civil 3D accepts only ids of the open pay item file; the error now says so.
- `section_view_group_set`: `section_views_create` places single views without a group, so the operation found none;
  new `create_at` makes a section view group of every sample line.
- Probed live: `superelevation_view_create` also works on an alignment without superelevation data (empty view).

**A - corridors and quantities**
- `corridor_transitions_set`: transition sets of subassembly parameters along a baseline (start / end station and
  value, linear, bay taper, cubic, parabolic); add, remove or replace sets; import from and export to CSV.
- `corridor_baseline_set`: make a baseline follow a grading feature line.
- `corridor_region_edit`: also clears extra stations, removes station overrides, and matches another region (all,
  assembly and targets, or frequency).
- `pay_items_set`: open a pay item file (CSV, TransXML, Florida DOT, takeoff template); attach, remove or clear pay
  item ids on objects; set the pay items of corridor feature-line codes.
- `quantity_report`: the material quantity report of a sample line group's material list through an XSL stylesheet.
- `section_view_group_set`: group plot style, section label sets per source, update the layout.
- `profile_views_stacked_create`: 2-10 stacked profile views with top / middle / bottom styles.
- `superelevation_view_create`: a superelevation view of an alignment (empty where it has no superelevation data).
- Reads: `get_corridor_transitions`, `get_corridor_regions` (extra and overridden stations, feature-line baselines),
  `get_corridor_codes` (point / link / shape codes, feature-line codes with pay items), `get_pay_items`.

**B - networks and sheets**
- `profile_view_overrides_set`: per profile view, hide or restyle profiles, gravity pipes and structures, and (2025
  and later) pressure pipes, fittings and appurtenances. Read: `get_profile_view_overrides`.
- `profile_hatch_set`: hatch areas of a profile view between an upper and a lower profile with a shape style.
- `label_group_member_set`: single labels inside a label group (visible, location, rotation, flip, reverse, pin, text
  overrides, reset). Read: `get_label_group`. `label_set` now points there for group labels.
- `surface_operations_set`: enable, disable, reorder or remove (with `confirm`) operations of a surface definition,
  then rebuild. Read: `get_surface_operations`.
- `point_group_create`: `custom_query` (Civil 3D query text) and `point_groups` (a group of other groups).
- `surface_definition_add`: kind `point_file` with a point file format.

## 0.27.0

AutoCAD features and Civil 3D styles (`claude/AUTOCAD_STYLE_GAP_0.26.md`, packages A-F; ROADMAP #81 - #86, closes #46).
23 new edit operations, 195 in all; `entity_set`, `text_set`, `draw_dimension`, `xref_attach` and `get_style` extended.
Type-check 2025 / 2027 clean, 2024 only the known `SwapPartSize` reference error. Offline tests ALL OK. Live on Civil
3D 2027 (laptop build 0 errors, 2024 / 2025 / 2027 deployed): `run_v027.bat` 130 / 130 (first run 115 / 121), regression
`run_v026.bat` 40 / 40. The publish PDF was checked by eye: an A1 and an A3 page, each border complete.

Fixed during the live run:
- `label_set`: a property the label type does not support (a station-offset label cannot be flipped) is skipped with a
  warning instead of rolling back the batch. Pinning puts a label back on its anchor and a pinned label cannot be
  moved (probed live), so `location` with `pinned: true` is refused, a pinned label asks for `pinned: false`, and
  `pinned: false` is applied before the move.
- `object_set` style on a surface: surfaces take their style by ID (setting the name threw "need to override property
  StyleName"; this was there before 0.27).
- `layer_viewport_set`: each override flag is switched on before its value (the flag copied the layer's own colour and
  lineweight over the new ones).
- `xref_clip`: an inverted clip is refused. AutoCAD keeps it in an extra round-trip record the API does not write, so
  `inverted` was silently ignored; use XCLIP > Invert clip in Civil 3D.

**A - text, labels, alignment geometry**
- `text_set` (rewritten): rotation, position, justification, text style, width factor and oblique angle for TEXT and
  block attributes; wrap width, line spacing and background mask for MTEXT; several objects at once (`handles`).
- `label_set`: existing Civil 3D labels - rotation, location, flip, reverse, pin, leader, style, layer, text overrides
  per style component, clear overrides, reset (all / location / properties).
- `alignment_geometry_edit`: edit an alignment by PI (move a PI, set or remove the curve at a PI with radius and
  spirals, insert or delete a PI, or replace every PI). The alignment object, its profiles, views and labels are kept,
  and so is its starting station. Tangent - curve - tangent layouts; offset and curb-return alignments are refused; a
  curve that does not fit rolls the batch back.

**B - style editor**
- `style_set`: any settable value of a style by path, e.g. `graph_style.vertical_exaggeration`,
  `bottom_axis.major_tick_style.interval`, `left_axis.title_style.text`, `contour_style.major_contour_interval`,
  `marker_type`; label style properties. `get_style` now lists every path with its current value (`settable`, with
  `filter`) and the display components (`display`).
- `style_display_set`: display (visible, colour, layer, linetype, lineweight, linetype scale, plot style), hatch
  (pattern, angle, scale, spacing, type), marker and label components of a style per view (plan, model, profile,
  section); `component: "all"`. A layer named there is created when missing.
- `label_style_edit`: change components of an existing label style (text, height, colour, attachment, offsets, angle,
  visibility, border, rename, remove) and add text components, without rebuilding it.
- `style_transfer`: import styles from another drawing or template, or export styles into one (written after the
  commit); conflicts ignore / rename / override.
- `list_styles` / style kinds: `section_view`, `marker`, `code_set`.

**C - geometry editing**: `entity_offset` (side point, both sides, repeated), `entity_explode`, `entity_join` (mixed lines
and arcs become one polyline), `entity_mirror` (text kept readable unless `mirror_text`), `curve_break` (at points, or
cut out a gap), `curve_extend` (to a point or a boundary), `polyline_edit` (insert, remove, move, bulge, widths, close,
elevation), `entity_array` (rectangular, polar, along a path).

**D - properties and display**: `entity_set` lineweight, linetype scale, transparency, plot style (and colour / linetype
ByLayer / ByBlock); `draw_order`; `layer_viewport_set` (per-viewport layer overrides); `hatch_set`; `table_set` (cells,
rows, columns, widths, heights).

**E - publish**: `publish_pdf` - layouts of different paper sizes in one PDF through AutoCAD's Publish (DSD +
`Publisher.PublishExecute`), closing roadmap #46. The drawing must have been saved once.

**F - drafting**: `draw_dimension` adds rotated, radial, diametric, angular (3-point and two lines), arc length and
ordinate (radial / diametric / arc length from a circle or arc handle); `draw_xline` (xline or ray), `draw_mline`,
`draw_solid`; `xref_attach` overlay, rotation and scale; `xref_clip` (rectangle or polygon, remove; an inverted clip is not in the API and is refused).

The standard tool description grows from 32.6 KB to 35.6 KB.

## 0.26.0

Phase 2 of `claude/PHASES.md`: sheet quality and token cost. Live on Civil 3D 2027 (laptop build 0 errors, 2024 / 2025 /
2027 deployed): `run_v026.bat` 40 / 40 (its own fixture: surface, crest / sag profile, gravity and pressure networks
along and across the alignment, section views, catchment, title-block layouts, A0 layout; the fit PDF was checked by
eye: the whole A0 border on the A1 page), regression `run_v025.bat` 26 / 26. Offline: smoke test ALL OK (incl. the new
`resources_test.py`), `gen_docs --check`; type-check 2025 / 2027 clean, 2024 only the known `SwapPartSize` reference
error.

Fixed during the live run: `crossing_pressure_labels_add` used the general pressure pipe label styles, which Civil 3D
refuses for crossing labels (it now uses the crossing profile styles and reports why a pipe was not labelled) - this
closes the 0.25 live-test debt; PI labels use the tangent intersection label styles (Civil 3D refused the point of
intersection ones) on an alignment opened for write; without a style name an operation no longer picks a "No Labels" /
"No Display" style when the drawing has no "Standard" one; section part labels count parts shown in the group's views
but not cut by that sample line as `notCutHere`, not as failures.

**Labels (roadmap C / #74)** - 6 new edit operations, 172 in all
- `section_labels_add`: in the section views of a sample line group, labels for gravity pipes and structures shown in
  the views, pressure pipes crossing the sample lines and fittings / appurtenances near them, label groups for one
  sampled source (major / minor offsets, grade breaks, segments, corridor points), and sample line labels.
- `section_view_label_add`: an offset-elevation label at an offset and elevation, or a depth label between two points.
- `profile_labels_add`: profile station (major / minor), horizontal geometry point, grade break, crest and sag curve and
  line label groups in a profile view.
- `crossing_pipe_labels_add`: gravity pipes crossing a profile view (CrossingPipeProfileLabel, Civil 3D 2027 only; 2024 /
  2025 refuse it with a message).
- `catchment_labels_add`: catchment area labels and flow-segment labels.
- `segment_labels_add`: parcel segment labels, and general segment labels on lines, arcs, polylines and feature lines.
- `alignment_labels_add` also adds PI labels (arcs, spiral-curve-spirals, tangent-tangent PIs), design speed, station
  equation and superelevation critical point label groups.

**Sheets**
- `sheet_index_table` (#37): layout tab order and name with sheet number, title and revision read from the title block's
  attributes (tags given or found from common names); drawn as a table with `at`, otherwise read only. Missing values
  stay blank and are reported per layout.
- Fit to paper (#47): `page_setup_set scale: "fit"` now plots the layout's extents (the "Layout" plot area is the paper
  itself, so fitting it changed nothing for an A0 layout on A1) centred, and reports plot area, centring and scale.
  `plot_pdf` re-applies the layout's plot area, scale, rotation and centring after switching to the PDF device, and
  warns when `paper` is given for a layout on other paper that is not set to fit.

**Tool description and MCP resources (#80)**
- New default level: each action shows its required parameters, a count of optional ones and the start of its summary
  (about 33 KB instead of 57 KB, 57 %); the description tells the client to call `help` (topic=name, several
  comma-separated) before first use. `C3D_MCP_FULL=1` restores the full description; `C3D_MCP_COMPACT=1` is unchanged.
  In split mode the edit and import tools point to `civil3d_read` help.
- MCP resources: `civil3d://help` (every name by group), `civil3d://help/{topic}`, `civil3d://drawing`
  (get_drawing_info). Read-only mode serves no edit entries.

**Audit, second pass** (`docs/AUDIT_0.26.md`), applied after the first live run and re-tested: laptop build 0 errors,
`run_v026.bat` 40 / 40, package RESULT=OK. Offline suite ALL OK; type-check 2025 / 2027 clean.
- Remote clients (`--run-chatgpt-tunnel`): the server now starts with `--remote`. A client that is not on this PC can
  name files (`inspect_file`, `list_entities` path, the import checks, `model_compare`, `pp_sheets_plan` template) only
  when `policy.json` sets `allowedRoots`; before, a cloud chat could read any drawing or workbook the Windows user can
  open. The open drawing stays readable without a policy.
- A mistyped server option stops the server (exit 2). It used to be ignored, so `--readonly` for `--read-only` started
  a server that could edit.
- An edit that arrives while a command or dialog holds the drawing's lock is answered as busy and can be sent again
  with the same `request_id`; it used to be recorded as the edit's final error.

## 0.25.1

Fixes from an independent review of 0.25.0 (ChatGPT, two passes, 29 Nov; logs in that workspace's
`docs/RECHECK_0_25_0_*.log`), each checked against the code before merging. ChatGPT's own live run on Civil 3D 2027 with
these changes: `run_v025.bat` 26 / 26; rerun on the laptop build of 0.25.1: 26 / 26 (build 0 errors, package RESULT=OK). Offline: all suites, smoke test (now also runs model_compare, compact and
client-config tests), `gen_docs --check`, ledger harness; type-check 2025 / 2027 clean.

**Band table refresh (#6)**
- An untagged (0.24) old table is no longer erased by default: candidates are screened by type, geometry inside the
  frame and the absence of any tag, and replacing them needs an explicit `erase_untagged: true` (a dry run shows the
  count). Before, every object on the two band layers touching the frame was erased.
- A replay with the same `request_id` returns the recorded result instead of rebuilding a different batch (edit
  `workflow` identity, as the sheet workflow does).
- Refused: an imperial drawing, a profile view of another alignment, truncated part or tag lookups, empty selectors.

**Model vs drawing (#8)**
- Tags are matched by exact source (case-insensitive), not by substring; parts tagged by another import are listed as
  only in the drawing instead of being matched by name.
- SewerGEMS: Civil 3D's flow direction is compared too (`list_pipes` reports `flowDirection`); a reversed pipe shows the
  drawing's own start -> end.
- WaterGEMS: tagged mains missing from the export and tagged appurtenances that match no PRV are reported (service taps
  and generated gate valves still excluded); duplicate tags reported; a tagged PRV is preferred over an untagged one;
  conflicting export rows refused.
- Missing drawing values (bore, ends, positions, lengths, cover) are reported as differences instead of skipped.
- Requires a metric drawing; `model`, `network`, `source` and tolerances validated.

**Other**
- File policy (plugin and server): a whole-drive root such as `C:\` is kept fully qualified (it was trimmed to `C:`, which
  .NET reads as the current folder on C:); a policy path that is a directory, a link or over 64 KB counts as an unusable
  policy (access refused) rather than no policy; the policy is re-read on every check.
- `check_layer_names` uses the given `target`; `qa_checks` marks counts from truncated networks as lower bounds and
  `checks: []` runs nothing.
- Client set-up keeps an existing `--read-only` flag when the launcher changes.
- Bridge replies: each received chunk is scanned once for the line end.

**Known, not fixed** (from the review): the file policy compares paths lexically (junctions / links inside an allowed
root are not resolved); `check_layer_names` regex has no time limit (inputs are size-capped); identical export file
names from separate imports are not told apart by `model_compare`.

## 0.25.0

Phase 1 of `claude/PHASES.md`: the round-trips the 0.24 import tags were for, QA checks and four small API closures.
Tested live on Civil 3D 2027: `tests\run_v025.bat` 25 / 25 (SewerGEMS sample in a new metric drawing),
`run_watergems.bat` ALL PASS and `run_v025_water.bat` 5 / 5 (WaterGEMS import tags 175 / 175, model_compare identical
on a fresh import), split profile views via `property_set` PASS, and #18 the block attribute round trip `run_v025_blocks.bat` 9 / 9
(a real A1 title block with 12 attributes, copied with `block_import` from a drawing read without opening it). Offline: `tests/model_compare_test.py` 10 tests and the
existing suites OK. Built for 2024 / 2025 / 2027 (laptop build: 0 errors).

Still not tested live: `crossing_pressure_labels_add` (the water sample has no pipe crossing a main: needs a crossing
fixture).

**New: model vs drawing (#8)**
- `model_compare` (model: sewergems | watergems): the export against the network in the drawing, matched by the import
  tag (element ID) and, for untagged parts, by the name the import gives them. SewerGEMS: structure position, rim,
  sump, name; pipe inverts at both ends, inner diameter, plan length, connectivity and flow direction. WaterGEMS: pipes
  cut into pieces by the import compared as one (lengths summed, end positions), material and size from the
  description, minimum cover against the import's cover (only when the network has a reference surface); PRVs. Pipe
  ends may stop short of their node by `fitting` (0.3 m) at fittings and valves (measured live: 0.055 - 0.27 m). Parts only in the model / only in the drawing, duplicate
  tags. Facts beyond `tolerances` (level 5 mm, length / position 50 mm, diameter 5 %), no pass / fail.

**New: band table refresh (#6)**
- `band_table_refresh`: one SewerGEMS line's drawn band table redrawn from the drawing as it is now - the chain of
  structures along the line's alignment (`network_trace` between the structures at its ends), today's rims, pipe
  inverts, depths, chainage, slopes and sizes - erasing the old table in the same transaction.
- The SewerGEMS import now tags every line and text of its band tables (`band table: <network>`, line name, run), so
  the refresh finds them by tag; tables of 0.24 imports are found by their layers inside the table frame
  (`erase_untagged`, default true).
- Drawing operations (`draw_line`, `draw_text`, `draw_annotations` items, ...) accept `source_id` + `source` (+ `run`)
  and write the import tag on what they draw.

**New: QA checks (#19)**
- `qa_checks`: objects on layer 0 (model space), records purge would remove, structures with no pipes, gravity pipes
  with a free end, out-of-date surfaces and corridors. Counts and handles.
- Read `list_unused`: what purge would remove now, without edit permission. `list_surfaces` reports `outOfDate`.

**New: small API closures**
- `structure_resize` with `rim` / `sump`: resize junction structures to levels (`ResizeJunctionStructure`), then pin the
  levels (automatic rim and sump control off): live, Civil 3D's automatic control otherwise kept the old levels.
- `surface_tin_edit`: all deleted lines (and all deleted vertices) in one surface operation (`DeleteLines` /
  `DeleteVertices`); an edge or vertex given twice is deleted once.
- Read `profile_view_point`: drawing points -> station / elevation and back (`FindStationAndElevationAtXY`).
- Read `alignment_cross_slope`: superelevation cross slopes per lane / shoulder at stations (`GetCrossSlopeAtStation`).
- `list_pressure_pipes`, fittings and appurtenances report the object description (`objectDescription`, what the
  WaterGEMS labels show); `list_pipes` / `list_structures` report `description`.

## 0.24.0

The API gap packages of roadmap #69 - #80 (`docs/API_GAP_0.23.md`). Tested live on Civil 3D 2027: `tests\run_v024a.bat`
58 checks and `tests\run_v024b.bat` 41 checks, ALL PASS; the 0.22 and 0.23 suites and the SewerGEMS import pass again
on the same build. Built for 2024 / 2025 / 2027.

**New: gravity network editing (#69)**
- `pipe_break` (split a pipe with an existing or new structure, grade kept), `parts_move` (to another network),
  `pipe_connect` (connect / disconnect an end), `pipe_regrade` (slope holding the start or end invert),
  `pipe_end_adjust` (to the structure centre or walls), `structure_resize` (by pipe depths), `pipe_flow_direction`.
  Parts are named by handle or by name (with `network`).
- Read `network_trace`: the chain of pipes and structures between two parts, with length, slopes and levels.

**New: data on objects (#70, #71)**
- `udp_set`: write user-defined property values on COGO points and parcels (type-checked; enumerations by value).
- `parcel_set` (number, address, tax ID, style), `point_group_action` (lock, unlock, update, delete its points with
  confirm). `list_styles kind: parcel`.
- `property_set`: an allowlist of single Civil 3D settings (starting chainage, profile update mode, profile view
  ranges and split, pipe flow / hydraulics, structure sump control and depth, corridor triangle length / region lock /
  rebuild), each read back before / after.

**New: import provenance (#72)**
- `source_tag_set` and read `get_source_tags`: source model, element ID and import run stored as XData (C3DMCP) on the
  object. `pipe_network_add` and `pressure_add` take `source_id` per item; the SewerGEMS and WaterGEMS imports now tag
  every structure, pipe, fitting and appurtenance with its model ID (prerequisite for #6 and #8).

**New: pressure runs (#73)**
- `pressure_run_edit` also removes bends and vertical bends, follows a profile at an offset, sets the vertical offset
  type, resets the reference profile and breaks a run in two.

**New: labels (#74)**
- `alignment_labels_add` (major / minor stations, geometry points), `profile_grade_labels_add`,
  `spanning_pipe_label_add` (plan or profile view), `profile_view_depth_label_add`, `crossing_pressure_labels_add`.

**New: TIN surfaces (#75)**
- `surface_tin_edit` (add / move / delete vertices, set elevations, add / swap / delete edges, raise all or inside a
  polygon), `surface_simplify`, `surface_smooth` (natural neighbour), `surface_minimize_flat_areas`,
  `surface_mask_add`; reads `tin_triangles`, `tin_vertices`.

**New: command runner, first step (#76)**
- `command_run`: an allowlist of commands with no API and no dialog (audit, audit_fix, regenall, purge_regapps,
  purge_zero_length, purge_empty_text, zoom_extents), queued after the commit and audited.

**New: alignments, plan production, AutoCAD (#77 - #79)**
- `alignment_reverse`, `alignment_copy_to_site`, `alignment_to_polyline`; reads `alignment_stations`,
  `alignment_distance`; `get_profile_elevation` adds the grade and the station label.
- Reads `list_view_frames` (view frame groups, frames, match lines) and `list_civil_tables`.
- `draw_spline`, `draw_ellipse`, `draw_wipeout`, `draw_field_text` (file name, dates, author, title, layout or any
  field), `group_create`, `group_edit`; read `list_groups`.

**Smaller tool description (#80)**
- `C3D_MCP_COMPACT=1` lists only the action and operation names (about 12 % of the full description, ~1,700 tokens);
  the client reads details with `help`, which now takes several topics separated by commas.

**Fixed during the live test**
- `network_trace`: Civil 3D's shortest path leaves out the end part; it is added.
- `surface_mask_add`: Civil 3D needs a render material even for a display mask; the drawing's Global material is used.

## 0.23.0

Code audit 0.23 (`docs/AUDIT_0.23.md`) and the coordinate system (roadmap #39). Tested live on Civil 3D 2027
(`tests\run_v023.bat`, 56 checks); built for 2024 / 2025 / 2027.

**New**
- `get_coordinate_system`, `list_coordinate_systems`, `transform_coordinates` (drawing <-> longitude / latitude) and
  the edit `coordinate_system_set` (applied after the commit; a dry run only validates; `.` clears it).
- File boundary on both sides (`plugin/Core/FilePolicy.cs`, `server/filepolicy.py`): full paths only, no device paths,
  nothing in the bridge folder, no writes under Windows / Program Files / Startup / plug-in folders, never an
  executable or script type. Optional `%LOCALAPPDATA%\C3dMcpBridge\policy.json` with `allowedRoots` (fails closed).
  Workbook / CSV inputs: 64 MB and 200,000 rows; layer QA pattern 300 characters.

**Fixed**
- H-1: failed edits reached the client as successes on MCP SDK 1.9 - 1.18. `requirements.txt` now needs 1.19+ and the
  server refuses to start on an older SDK.
- H-2: `points_export` could write any extension into any folder; data extensions only, through the file policy.
- H-3: one failed socket accept stopped the bridge for the session while it still reported itself as listening; the
  accept loop now backs off and continues.
- M-1: "permission not granted" was stored as the request's final result; now retryable after MCPALLOW.
- M-2: a commit that throws left no receipt and skipped clean-up; now a rolled-back receipt (`failedAt: commit`).
- M-3: material-volume sampling is limited to 2,000,000 samples (a tiny step froze Civil 3D).
- M-4: whole-number parameters (decimals, per_row, columns, count, colour indexes) refuse text, fractions and
  out-of-range values instead of silently changing them.
- M-5: bridge replies have one deadline per call; cancelled reads are abandoned within 0.5 s (edits never are).
- M-8: a request without the token gets one answer and the connection is closed.

**Installer** (developed as 0.22.1, not released separately)
- The civil3d entry was no longer picked up: Claude Desktop 6.x reads
  `%LOCALAPPDATA%\Claude-Data\claude_*\claude_desktop_config.json`, which the installer did not write. It now writes
  that file too (plus the classic and older Store locations).
- Client set-up moved from `configure_clients.ps1` to the server exe (`c3d-mcp-server.exe --configure-clients`), so
  company policies that block PowerShell scripts no longer stop it. Each file is backed up, merged, written in one step
  and read back; an existing entry keeps its args and env.
- `install.bat` stops while Claude Desktop is running (it would write its old settings back over the new entry);
  `/claude_open` overrides. It unblocks the downloaded files and writes `install_result.txt`.
- `uninstall.bat` removes the civil3d entry from Claude Desktop and Codex too.
- Codex (and the ChatGPT desktop app, which shares its config) gets `C3D_MCP_SPLIT = "1"`: separate read / edit /
  import tools, so reads can be allowed without edits (as the CSI MCP servers do). An existing value is kept.
- `c3d-mcp-server.exe --run-chatgpt-tunnel` starts OpenAI's `tunnel-client` with the server read-only
  (`--mcp.stdio-send-initialized-notification`, health on 127.0.0.1:0), replacing the hand-written PowerShell.
- An entry left from a source install (`python.exe` + `server.py`) became exe + `server.py` after the update, and the
  exe refused the argument ("could not start"). The installer now drops every argument except `--read-only`, and the
  server ignores unknown arguments with a warning instead of exiting.
- Test: `tests/client_config_test.py` (offline).

## 0.22.0

**New**
- `list_entities` reads inside a block definition (`block`) and the model space or a layout of another drawing on disk
  (`path`), without opening it: e.g. a standard manhole or basin detail. Nested blocks show as INSERT and can be read
  the same way.
- `style_copy`: copy any Civil 3D style (label, object, band, band set, ...) under a new name, so the copy can be
  edited and the original kept.
- `profile_view_bands` with `band_set` now uses Civil 3D's own band-set import (copying the rows only when Civil 3D
  refuses), and takes `rows` to set the profiles / network / gap of each imported row.

**Fixed**
- `profile_pvis_set`: changing only a PVI's elevation kept no vertical curve (it was removed and re-added plain). The
  PVI is now moved in place and keeps its parabola, asymmetric parabola or circular curve (`curvesKept`). A curve that
  was asked for and cannot be made now fails the edit (nothing applied) instead of a warning with the curve missing.
  (ChatGPT audit H5)
- A failed or dry-run batch could leave a profile's PVIs changed: Civil 3D does not undo PVI edits when the transaction
  is aborted. `profile_pvis_set` now snapshots the profile and the engine puts it back before any rollback
  (`EditContext.BeforeAbort`). Found by the new live test.
- `get_alignment_geometry`: the note said directions were counter-clockwise from east. Directions are now computed from
  the coordinates and given as `bearing` (azimuth, clockwise from north), `angleFromEast` and `quadrantBearing`
  (e.g. N 45°30'00.0" E); curves give `startBearing` / `endBearing`; a spiral's left/right is `turn`.
- `inspect_file`: `limit` capped only the entities of each layout, so a large template could return 100+ KB. It is now
  one budget for the whole reply (layout entities, blocks, views, page setups) with a `truncated` list; `layout` reads
  one layout only.

## 0.21.0 (not released on its own: shipped in 0.22.0)

**New**
- `show_objects` (read): select objects and zoom to them, or zoom to a window, so the client can show the person what it
  found. Changes only the view and selection, never the drawing. Objects on a layout make that layout current. (#52)
- `profile_view_labels_add`: label the network parts shown in a profile view (gravity pipes and structures, pressure
  pipes, fittings, appurtenances), with optional styles. Parts already labelled in that view are skipped. (#15)
- `get_material_volumes` takes `from_station` / `to_station`: totals cover only the sample lines in that stretch. With a
  material list of existing ground vs a corridor surface this gives corridor earthwork by station range. (#16)

**Fixed**
- Corridor surfaces stayed empty ("point outside surface") after a corridor was created or rebuilt by the MCP: their
  TINs are now rebuilt after the commit (corridor_surface_add, corridor_rebuild and every operation that rebuilds a
  corridor).
- `get_material_volumes` found no surface for corridor surface items (named "<corridor> <surface>" in the material
  list); it now resolves them through the corridor, and warns when a surface gives no elevation at all.

**Protocol hardening** (from the ChatGPT protocol audit, `docs/MCP_PROTOCOL_AUDIT.log`; reviewed and merged)
- Edit ledger: finished request IDs are no longer evicted, so a replayed ID can never run twice; at 8,192 IDs per
  Civil 3D session new edits are refused (restart Civil 3D). A failed edit may be resent with the same ID only when it
  timed out in the queue before it started (`retryable: true` in get_edit_status); any other error needs a look at the
  drawing first.
- Failed edits and failed imports/sheets now come back as MCP tool errors (`isError`) with the full receipt attached,
  so clients no longer treat a rolled-back batch as success.
- A cancelled MCP call sends no further bridge requests (later import / sheet stages stop); an edit already sent keeps
  its request ID.
- Bridge transport: request 4 MiB, reply 32 MiB and discovery file 16 KiB limits; a reply cut off mid-line, without a
  status flag or without a result is reported as an error; an idle connection is dropped after 5 s; a partial request at
  end of stream is never run.
- `check_default_names` reads every list from one drawing (takes `target`); sheet stages stop after 8 attempts;
  stricter input types (`dry_run`, `skip_xref_layers`, help `topic`); `requirements.txt` pins anyio and pydantic.
- Tests: `tests/live_protocol_test.py` (`run_protocol.bat`), `tools/ledger_audit` (offline ledger check).

**Installer**
- `install.bat` now adds `civil3d` to Claude Desktop (classic and Microsoft Store / MSIX installs) and Codex itself
  (`package\configure_clients.ps1`): other servers and settings are kept, files are backed up first, invalid JSON is
  left unchanged and reported. Before, it only wrote snippets: a snippet pasted whole into a config that already had
  `mcpServers` made the file invalid, and the Store version of Claude reads its config from another folder.

Live test: `tests\run_next.bat` (Civil 3D 2027, ALL PASS); `tests\run_configure_clients.bat` (sample configs, ALL PASS).

## 0.20.0

**Found in the live test**
- `section_volume_tables` made the drawing unsavable ("object cannot be saved ... no file was created"): Civil 3D leaves
  every table made by `CreateVolumeTable` open for write once the edit ends. The bridge now releases those tables after
  every edit (committed, rolled back or dry run) and reports any it cannot release.
- `diagnose_save` crashed Civil 3D with its file filer; it now always scans with a copy filer (the %TEMP% copy is the
  real save check).
- `ping` answers within 2 s while Civil 3D is busy (e.g. the permission dialog is open): `busy: true`.
- A second edit while one is running (or waiting for the permission dialog) is refused at once, not after 30 s.
- SewerGEMS / WaterGEMS: a retry with the same request_id during a later phase says `pending: true`.
- `block_import` with `replace` never changes the drawing's own layers or styles.
- `assembly_create` attaches each subassembly to the outer edge of the previous one on its side.
- `network_interference` within one network skips pipes connected to each other (pressure fittings included).
- `surface_solids_create` with `overwrite` keeps the old file when making the solids fails.
- `labels_add` / `pressure_labels_add` skip parts already labelled; `network_styles` restyles existing labels.

**MCP server**
- Tools are async: the blocking bridge call runs in a worker thread, so pings, cancellation and other requests are served
  during long edits; progress is reported every 10 s while Civil 3D works (permission dialog, imports).
- Clear error text from failed calls; edits with non-object operations are refused up front.

**Bridge**
- `bridge.json` is written atomically; the client retries a half-written file.
- A dry run is not recorded under its request_id (the real edit can reuse it); the request ledger drops its oldest
  finished entries instead of refusing all edits after 8192; a second edit is refused while one is running (permission
  dialog, plotting).

**Edit operations**
- `entity_copy` / `block_define` deep-clone (attributes and polyline vertices kept; copies stay in their own space).
- Indexes (`index`, `size_index`, feature-line `elevations` / `radii`) must be whole numbers in range; never clamped.
- `part_swap` needs `names` or `handles`; handles must belong to the network.
- File paths must be full paths in every file input / output; `inspect_file` accepts repeated attribute tags.
- At most 200 warnings per batch; `pipe_ground_profile` at most 2000 samples per pipe; `sample_surface` refuses an
  interval that would exceed 20000 samples; `sample_lines_create` warns at its 5000-line cap; a silently renamed
  pressure part is reported.
- WaterGEMS / SewerGEMS imports report a still-running import as pending and survive an expired cached reply.

**New**
- `diagnose_save` (read): why a drawing cannot be saved (header styles, every object written through a probe DWG
  filer, a copy written to %TEMP%). `tests\run_save.bat` replays the 0.15-0.19 live suites and runs it after every edit.

## 0.19.1

**Installer**
- `install.bat` and `uninstall.bat` install for the account signed in to the desktop. When the window runs as another account (Run as administrator with someone else's credentials, Run as different user, common on servers and domain controllers), they stop before copying or deleting anything and say which account the window runs as. Previously the plug-in and server went into that other account's profile. They also print which account they install for. No admin rights are needed.

## 0.19.0

Third batch from the Civil 3D API review (roadmap #53, #68). 70 read actions, 130 edit operations. Live test: `tests\run_model.bat`; ALL PASS on Civil 3D 2027 together with `run_civil`, `run_data`, `run_geometry` and `run_extras` in one drawing.

**Corridors**
- `get_corridor_feature_lines` (#53): feature lines by code over a station range: side, start / end station, plan and 3D length, offset and elevation range, points `[station, offset, elevation, x, y]` (thinned to `max_points`); plus the point / link / shape codes the sections in that range carry.
- `corridor_feature_line_export`: a corridor feature line (code + index or side) as an alignment, a profile on an alignment, 3D polyline(s), or a static grading feature line.
- `corridor_points_export`: COGO points at the feature-line points (all codes or chosen ones) in a new point group.
- `get_corridor_targets` / `corridor_targets_set`: subassembly targets (surface, width / offset, elevation) per region, set to surfaces, alignments, profiles or drawing objects.
- `corridor_slope_pattern_add`: slope pattern between two corridor feature lines (a style is created when the drawing has none).
- `corridor_solids_export`: 3D solids (or bodies) from shapes and / or links, for the corridor, a baseline or a region range; returns the total solid volume.

**Surfaces**
- `surface_definition_add`: contours, DEM files, point groups, drawing objects (points, lines, blocks, text, 3D faces, polyface meshes), wall breaklines, breakline (.flt) files; rebuilds and reports points and elevations.
- `surface_create_from`: from LandXML, a DEM (grid surface), a .tin file, a cropped area of another surface, or a static copy of a corridor surface.
- `surface_snapshot`: create / rebuild / remove.
- `surface_solids_create`: 3D solids to a depth, a fixed elevation or another surface (or to a DWG file after commit); returns the total volume.

**Hydrology**
- `catchment_create` / `list_catchments`: catchments from a boundary on a surface, flow path traced downhill from a point (or given), percent impervious, runoff coefficient, discharge structure; area, perimeter, flow path length, time of concentration.

**Limits found in the live test**
- Corridor exports need a site: an exported alignment goes into a site named `Corridor Exports` unless `site` is given. Objects sharing a site interact; a feature line laid over an alignment of the same site was flattened to elevation 0, so grading feature lines are exported siteless by default, as static copies built through the feature line's own points.
- `TinSurface.CreateByCropping` writes only into another drawing; `surface_create_from` crop pastes the source surface into a new TIN and clips it with a non-destructive outer boundary.
- Contours need `max_distance` > `weeding_distance`; the Civil 3D dialog defaults (100 / 15 / 4°) are used.
- `Catchment.ImperviousArea` is a 0-1 fraction; the MCP takes and reports percent.
- Wall breakline `elevation` is the absolute level of the offset side.
- A 5 x 5-cell ESRI ASCII grid was refused ("UnableToReadFile"); a 50 x 50 grid was read.
- `RunoffMethod`, `FlowPathLength`, `AverageSlope` of catchments exist only in the 2027 API; read by reflection (null on 2024 / 2025).
- Not tested live: `tin_file` source, DEM `null_elevation`, solids written to a DWG file, corridor solids per baseline / region.

**Developer tools**
- `tools/apitool` also lists public fields (value types such as `WallBreaklineCreationData`).

## 0.18.0

Second batch from the Civil 3D API review. 67 read actions, 120 edit operations. Live test: `tests\run_extras.bat` (Civil 3D 2027).

**Profiles**
- `profile_derive`: a profile from a corridor feature line (by code), an offset alignment's profile at a cross slope, or a static layout copy of a corridor or offset profile (Civil 3D refuses static copies of surface and layout profiles).

**Corridors**
- `corridor_baseline_add`: another baseline with its first region.
- `corridor_region_edit`: add, merge, split at a station, move start / end, extra stations, assembly frequency.
- `corridor_surface_set`: corridor surface boundaries (extents, feature-line code or points; outside / inside), masks, breakline codes.

**Surfaces**
- `surface_extract`: contours at an interval or at given levels, major / minor contours, border, watersheds, grid lines, optionally onto a layer.

**Networks**
- `pipe_curved_add`: curved gravity pipe by radius or through a point, connected to named structures.
- `part_swap`: swap gravity pipes / structures to another family and size.
- `parts_to_section_views`: show network parts in every section view of a sample line group.
- `pressure_run_edit`: bends at plan PIs, vertical bends at station / elevation, merge another run into a run.

**Sections**
- `section_volume_tables`: total-volume or material tables on every section view of a group (Civil 3D fills them once it has computed the material sections).

**Tests**
- `geometry_live.py` and `extras_live.py` name sample lines and pipe runs with the run's tag, so the live tests can share one drawing.

## 0.17.0

Road geometry, earthwork quantities and plan-production additions from the Civil 3D API review. 67 read actions, 110 edit operations. Live test: `tests\run_geometry.bat` (ALL PASS on Civil 3D 2027).

**Quantities**
- `material_list_create`: a material list on a sample line group, materials from surfaces (base / compare / above / below) and corridor shapes, with factors and the volume method. The surfaces are switched to sampled.
- `get_material_volumes`: cut / fill (earthwork) or material area at each sample line, incremental and cumulative volumes, totals. Civil 3D's own quantity results when it has computed them; otherwise surface materials are computed from the TINs across each sample line by average end area (`source: computed`). Corridor-shape materials need Civil 3D's Compute Materials.

**Profiles**
- `profile_create` PVIs accept vertical curves: symmetric parabola by `length` or `k`, circular by `radius`, asymmetric by `lengths`.
- `profile_pvis_set`: add, change (elevation or curve) or remove PVIs of a layout profile.
- `get_profile_geometry`: PVIs with grades, tangents with grade, curves with length, K, grade change and high / low point.

**Alignments**
- `alignment_create`: spiral-curve-spiral at each PI (`spiral_in`, `spiral_out`, `spiral_type`) and per-PI `curves`.
- `alignment_set`: station equations, design speeds, widenings of offset alignments.
- `alignment_connected_create`: connected alignment (curb return) between two alignments; the building block of an intersection.
- `get_alignment_geometry`: every line, curve and spiral with stations, radius, delta, PI, A-value; station equations, design speeds, offset and connected parents.

**Feature lines**
- `feature_line_edit`: elevations from a surface, at vertices or raised; PIs and elevation points inserted or deleted; curve radii.
- `get_feature_line`: vertices with plan distance, elevation, grades and radius.

**Plan production and data**
- `labels_place`: station-offset, alignment geometry (every line / curve / spiral), surface spot elevation, slope and contour labels, parcel area, profile PVI / crest / sag / tangent, station-elevation in a profile view, note labels.
- `profile_views_create`: several profile views of one alignment, `length` stations each, in rows or columns.
- `udp_create`: point or parcel user-defined property definitions (string, double with data type, integer, boolean, enum; defaults and bounds).
- `points_export`: COGO points (all or one point group) to a file in a point file format, after commit.

## 0.16.0

The MCP is kept to facts and actions; design judgement (codes, project criteria, quantities) belongs to the AI client. This release removes the built-in limits and adds the raw data design checks need. 63 read actions, 101 edit operations.

**Clean-up (facts only)**
- `network_hgl` no longer flags flooding or surcharge and has no `freeboard`. It returns each pipe's crown at both ends (by flow) and each structure's rim next to the HGL, with the differences `hglAboveCrownUp/Down` and `hglBelowRim`.
- `network_interference`: `clearance` (a design limit, default 0.3 m) becomes `within`, a search distance (default 1.0 m; `clearance` still accepted). The reply lists `pairs` with their gap and `overlap`, and counts `overlaps`; no conflicts or clashes are judged.
- WaterGEMS import: the build assumptions that were constants are now parameters and are reported under `assumptions`: `part_end_clearance` (2 m), `stand_in_od_factor` (1.15), `elbow_min_deflection` (5°), `elbow_tolerance` (6°). The cover check is described as a check of the requested `cover`, not of any code.

**New data reads**
- `get_part_data`: every catalogue field of the parts of a gravity or pressure network (wall thickness, material, sizes, custom fields) with units; filter by kind, part and field.
- `list_user_properties`, `get_user_property_values`: user-defined property classifications and values of COGO points and parcels.
- `get_sections`: ground sections at the sample lines of an alignment, by station range: each TIN surface sampled along each sample line as [offset, elevation] (read from the surface itself; Civil 3D's section objects returned no points through the API in testing). `sample_sources_set` (new edit operation) chooses which sources a sample line group samples, so sections exist. `sample_lines_create` now draws each line across the alignment (`left_width` / `right_width`, default 20 m); a line made from a station alone had no width and sampled nothing.
- `get_corridor_section`: a corridor's points, links and shapes (codes, offset, absolute elevation, height above the profile, areas) at the nearest frequency station.
- `sample_surface`: elevations at up to 20,000 points, or along a polyline / line (surface breakpoints or a fixed interval).
- `pipe_ground_profile`: ground, invert, centre, outside top and cover along every pipe of a network at a set interval, with min / max cover per pipe.
- `tests\run_data.bat`: live test of these reads in a new drawing.

**Robustness**
- **One target with several Civil 3D windows.** Each instance announces itself in `bridge-<pid>.json`; a Civil 3D started while another is running no longer takes over the MCP connection silently. `MCPSTATUS` switches on purpose, and when the target closes another running instance takes over. `ping` reports `pid`, `isTarget` and `otherInstances`.
- `points_import` refuses a file whose point numbers the drawing already has (re-importing them could crash Civil 3D).
- `get_sections` no longer calls `SampleLineGroup.GetSectionSources` (needs write access and crashed Civil 3D inside a read); default surfaces come from the sample lines' existing sections.
- Live test fixture for `network_interference` uses a circular pipe family.

## 0.15.1

Fixes from a ChatGPT review of 0.15.0:

- `network_interference`: pipes with an open end (no structure) were wrongly skipped as "sharing a structure" when a network was checked against itself, so crossings could be missed. Naming the same network twice (any letter case) now counts as one network. Only straight circular pipes are measured; curved or segmented pressure pipes and box / egg-shaped pipes are listed in `excludedPipes`, and `complete` says whether every pipe was checked.
- `network_table` and `network_hgl` use the pipe's real inner height for non-circular pipes (box, egg) instead of its width, and follow each pipe's flow direction: inverts in / out at a structure and HGL up / down are by flow, not by drawing direction; bidirectional pipes appear on both sides.
- `tests\run_civil.bat` adds an open-ended crossing and a box culvert case.

## 0.15.0

Civil 3D gaps from the roadmap (#41–45): 8 read actions and 10 edit operations (56 / 100 in all), live-tested in Civil 3D 2027 (`tests\run_civil.bat` in a new drawing, ALL PASS) and built for 2024, 2025 and 2027.

- **Network tables.** `network_table` draws a pipe, structure or pressure-pipe schedule as an AutoCAD table: from / to, size, material, length, slope and inverts for pipes; rim, sump, depth and the inverts in and out for structures. Civil 3D's own network tables cannot be created through .NET, so the table is a snapshot.
- **Survey points.** `points_import` reads a point file with any of the drawing's point file formats, optionally into a point group (description keys apply). `point_group_create` makes a point group from include / exclude filters (numbers, raw or full descriptions, names, elevations, wildcards), with optional style overrides. `description_key_create` adds a key (code, format, point style, label style, layer) to a key set. Reads: `list_point_groups`, `list_point_file_formats`, `list_description_keys`; style kind `point_label`.
- **Surface analysis.** `surface_analysis_set` sets elevation, slope or slope-arrow ranges (given, or N equal ranges) with colours and can turn that display on in a surface style. `surface_waterdrop` draws flow paths downhill. `get_surface_analysis` reads the ranges and watersheds.
- **Alignments.** `alignment_from_polyline` (with curves between tangents), `alignment_offset_create`, `get_superelevation` (curves, critical stations, slope of every lane and shoulder), `superelevation_slope_set`, `list_intersections`.
- **Hydraulics and clearances.** `hgl_set` writes HGL / EGL and flow to pipes and structures; `network_hgl` reads them and flags HGL above a rim (or within a freeboard) and above a pipe crown. `network_interference` finds pipe pairs of two networks (gravity or pressure, or one network against itself) closer than a clearance, with the gap, location and which pipe is above.

## 0.14.2

- Profile views made by the WaterGEMS import get bands again. `profile_view_create` takes `band_set: "auto"` (the WaterGEMS default): 'Standard' when it has bands, otherwise the band set with "Elevation" in its name and the fewest bands (in Civil 3D's metric template: EG-FG Elevations and Stations). That template has no 'Standard' band set, so views fell back to its first set, 'Stations Only'. The reply lists the band set and the bands, and warns when a view still has none.
- Profile data bands without a profile get the alignment's first profile (the ground), and its second profile when there is one, so they show values.
- `profile_view_bands` takes `band_set` to put every band of a set on an existing profile view; use it to add bands to views made earlier.
- SewerGEMS import takes `band_set` too (by default it keeps Standard and its drawn band table).
- `tests\run_bands.bat` checks the band sets of the open drawing and, in a dry run, that new and existing profile views get bands.

## 0.14.1

- The WaterGEMS live test verifies the active DWG's full path after Save As and stops before importing if the save fails, produces a warning, or leaves the source active. The bridge reports post-commit failures separately from the drawing transaction.
- Plan/profile sheets split at the smaller of the configured length and the available profile viewport width. Fitted plans use each split sheet's station interval, mapped through the Civil 3D profile view and alignment. Sheet previews and creation results include the interval.
- Sheet creation reports success only when every requested layout has its required viewports and all content transactions committed. Results identify completed, interrupted and pending layouts.
- Layouts are copied and filled one at a time. Long line lists are written in bounded transactions. Repeating the original request with the same UUID and drawing in the same bridge session resumes after a missing viewport, a rolled-back transaction or a lost reply. Changed plans require a new UUID.
- Offline regression coverage includes narrow viewports, split-sheet plans, missing copied viewports, a 100-sheet run, 1,050 line labels on one layout, lost replies, and refusal to import into an unverified DWG.

## 0.14.0

Plan and profile sheets from an office template, live-tested in Civil 3D 2027 on the Ridge ICD template
(`tests\run_pp_sheets.bat`, ALL PASS; the four-sheet PDF checked page by page).

- **`pp_sheets_plan` / `pp_sheets_create`.** Numbered layouts from a template sheet: profile viewport on the sheet's
  profile views (views mode, split above `max_length`, default 500 m) or on stacked plain-CAD profile rows (rows mode,
  `row_spacing` default 500 m); plan viewport zoomed to the sheet's alignments at a standard scale; list of lines,
  sheet label `( nn / NN )` and scale bar updated; key-plan box moved only when the plan area is inside the key plan.
- **`inspect_file`** reads a drawing without opening it: layouts, viewports, paper-space entities and attributes,
  xrefs, blocks, views, page setups.
- `list_entities` / `count_entities` take `layout`; `list_alignments` returns each alignment's `extents`;
  `viewport_set` takes `on`.
- `layout_from_template`: xrefs with relative paths are re-pathed to the template's folder; the template's viewports are
  re-created (viewports copied from another drawing stay inactive and plot blank) and switched on with the layout
  current. Replacing the current layout leaves it first.
- `viewport_set` changes a viewport with its layout current, so the change is not undone by the layout's viewport cache
  when the layout is next shown or plotted.

## 0.13.0

Sheets and AutoCAD set-up: 5 read actions and 21 edit operations (46 / 90 in all), live-tested in Civil 3D 2027 (`tests\run_sheets.bat`, 42 checks, ALL PASS) and type-checked against the 2024 and 2025 APIs.

- **Sheets.** `viewport_create` / `viewport_set` (window fitted or 1:N, named view, twist, lock, layers frozen per viewport), `view_create`, `layout_from_template` (a template layout with its page setup, title block and viewports), `layout_delete`, `page_setup_set` (named page setup, device, paper, plot style, rotation, scale), `title_block_insert`, `block_import`. Every draw operation takes `layout` to draw on paper space. Reads: `list_viewports`, `list_views`.
- **PDF.** `plot_pdf` plots several layouts into one multi-sheet PDF (`layouts`, or `"all"`) or one PDF per layout (`folder`). Each layout keeps its own paper and scale (switching to the PDF plotter used to fall back to Letter). Layouts are made current before they are plotted, as AutoCAD requires. Mixed paper sizes in one PDF are refused up front with the reason (plot-engine limit).
- **AutoCAD set-up.** `text_style_create`, `dim_style_create`, `mleader_style_create` (and `style` on text, dimensions and leaders), `linetype_load`, `annotation_scale_add`, `layer_state_save` / `layer_state_restore`, `purge`. Read: `list_cad_styles` (text, dimension, multileader and table styles, linetypes, layer states, annotation scales, page setups).
- **Xrefs and underlays.** `xref_reload`, `xref_detach`, `xref_bind` (after the commit), `underlay_attach` (PDF page or image). Read: `list_xrefs`.
- **Blocks.** `dynamic_block_set`; read `get_block_properties` (attributes and dynamic properties).
- New layouts are created without Civil 3D's automatic viewport and initialised at once, so viewports added in the same batch are real viewports.

## 0.12.1

Fixes from an external review (ChatGPT/Codex test run), each with an offline regression test in `tests/watergems_test.py`:

- WaterGEMS parts: a stand-in pipe is never smaller than the WaterGEMS bore (PVC Ø200 was drawn as DN150; now DN250). A PRV uses a pressure-reducing-valve part when the parts list has one; a gate-valve stand-in is listed in `standIns`. Laying depth allows for the stand-in's size, and the reply has `coverCheck`: the cover of every built piece from its real outside diameter and elevations against the WaterGEMS ground.
- WaterGEMS failures are explicit: `profile_views_at` is checked before anything is drawn, and once the network is committed every reply says `networkCommitted: true` with the state of each stage (`stages`) and the error, including stages the bridge rolled back.
- WaterGEMS retries go to the bridge, which compares the request (operations and `dry_run`) with the recorded one; the importer no longer returns a recorded result itself.
- WaterGEMS input: rows of one element that disagree on position, elevation, nodes, size or material are a problem (repeated time-step rows are still accepted). A CAD layer with more entities than can be read is refused instead of read in part (`list_entities` now returns up to 20,000).
- Mains for profiles are taken from a longest-first spanning tree, so looped networks plan in linear time (1,740-pipe grid: 0.1 s).
- `pressure_add` counts only connections that succeeded and reports each failed one.
- Split mode (`C3D_MCP_SPLIT=1`) adds `civil3d_import` for the SewerGEMS / WaterGEMS imports. The bundle loads in Civil 3D only (`Platform="Civil3D"`).

## 0.12.0

- Civil 3D 2024 and 2025 support next to 2027, from one source tree. Each release gets its own DLL, compiled against its API and runtime: 2024 → .NET Framework 4.8 (`Contents\2024`, with System.Text.Json; `Compat.cs` and `AssemblyResolver.cs` bridge the missing .NET members), 2025 → .NET 8 (`Contents\2025`), 2027 → .NET 10 (`Contents\2027`). `PackageContents.xml` has one component per release, so one bundle and one installer (`dist\C3dMcp.zip`) serve all three.
- `build.bat` / `build_package.bat` build every release whose DLLs are found: installed, set in `plugin\local.props`, or copied into `refs\YYYY\` (git-ignored). `build_package.bat` falls back to `plugin\prebuilt\YYYY\`, logs one `RELEASE` line per release, and also writes `dist\C3dMcp-source.zip`. New `setup_server.bat` creates the Python environment and runs the smoke test.
- Gravity pipe connections read `StartStructureId` / `EndStructureId` (present in all three releases). In Civil 3D 2024, `pressure_part_set` with a new size is refused with a clear message (no swap-size method in that API).
- Status: 2027 built and live-tested (WaterGEMS import, ALL PASS). The 2025 port passed the full live edit and read tests on its PC; the 2024 port built with 0 errors there. The merged 0.12 DLLs for 2024 and 2025 still need their live test.

## 0.11.0

- Import from Bentley WaterGEMS: `watergems_check` (export + drawing, nothing drawn) and `watergems_import` (pressure network with WaterGEMS names at a set cover, tees, bends and PRVs at the nodes, gate valves and service taps from CAD layers, plan labels with the real material and size, and an alignment, ground profile and profile view per main). A difference report compares the model with the drawn pipes.
- Pressure parts: `pressure_add` takes `name`, `description` and `part` (the exact part description) for pipes, fittings and appurtenances, and names the failing part in its errors. `pressure_labels_add` takes `handles` to label only some parts. `list_pressure_part_sizes` with `catalog: true` lists what the parts list's catalogue offers, and shows each listed part's style.

## 0.10.0

- Works with ChatGPT desktop and Codex as well as Claude: the installer writes a Codex TOML snippet next to the Claude JSON one, and the README covers each client. `--read-only` serves only reads, for ChatGPT in a browser through Secure MCP Tunnel.
- Bound edits and approval to a specific open drawing. Write calls now require the drawing `target` and a `request_id` UUID from `get_drawing_info`.
- Added `get_edit_status` and same-request deduplication for interrupted calls. A request that failed without changing the drawing (for example Civil 3D was busy) can be resent with the same ID. Repeated handles in one edit operation are resolved once per object.
- Validated SewerGEMS labels, flow paths, metric units, and catalogue sizes before writing. The import verifies pipe connections, bore, and inverts.
- Created the SewerGEMS network, profile objects, and styles in a shared transaction. Profile placement and band tables use a separately tracked edit with grouped line and text annotations.

## 0.9.0
- Import from Bentley SewerGEMS: `sewergems_check` (validate the export, nothing drawn) and `sewergems_import` (gravity network with SewerGEMS names and inverts, one alignment + ground profile + profile view per line). Reads the full-output workbook or FlexTable CSVs, honours `Is Reversed?`, maps the true bore to the catalogue size, optional rename table.
- Presentation for the import: plan styles and labels (flow arrow, `ø200 L=22m`, manhole names), alignments without labels on a layer that is off, *Profile View* style, and a LISP-style band table under every profile view (ground, invert with drops, depth, distance, slope ‰, diameter, material).
- Styles: `get_style` (what a label, band or band-set style contains), `label_style_create`, `network_styles`, `alignment_label_set`, `profile_view_set`, `profile_view_bands`, `band_style_set`; `list_styles` covers pipe/structure label styles and band styles.
- `parts_list_add_family`: add a catalogue part family with chosen sizes to a gravity parts list.
- `pipe_network_add`: structures and pipes take `name` and `description`.
- Known Civil 3D behaviour, now handled: a coned manhole cannot be shallower than frame + cone (about 1.7 m) and Civil 3D raises its rim silently; the importer uses a flat-topped manhole and reports any level it could not keep.

## 0.8.0
Code review and reorganisation; behaviour is unchanged except where noted.
- Plugin sources are grouped by subject, the same way in `Read/` and `Edit/`: drawing, terrain, alignments, corridors, gravity, pressure. The `...More` / `...Advanced` files are gone.
- Duplicated code removed: one generic find-by-name (`Core/Find.cs`), one paging helper for every list with a `limit`, one place for styles, file-path checks, text / angle / polyline helpers and parameter validation.
- Faster on large drawings and large batches: pressure networks and corridors come from the Civil 3D collections instead of a scan of model space; parts are resolved once per batch instead of once per pipe; pipe ends are matched to structures and fittings through a grid index instead of comparing every pair; surface statistics are computed once per surface; requests are read in blocks instead of character by character.
- Style and parts-list names are now readable: `list_styles` returns names (it returned only handles), pressure parts lists have a name before any network uses them, and without a style name an edit prefers the style called "Standard" over whichever style happens to be first (for pressure pipe labels the first one was "Null").
- A network without a reference surface / alignment now reports `null` for it instead of an error text.
- `docs/ACTIONS.md` is generated (`tools/gen_docs.py`) and the offline test fails when it is out of date.
- Small changes: `list_blocks`, `list_parcels` and `list_section_views` take `limit` and reply with total / returned / truncated like the other lists; `object_set` also handles assemblies; `draw_leader` without `height` follows the multileader style.

## 0.7.0
- Civil 3D: pressure_labels_add, section_views_create, assembly_create (stock subassemblies), corridor_create, corridor_surface_add, breaklines from existing feature lines / 3D polylines (`handles`); reads list_assemblies, list_parcels, list_section_views, pressure label styles in list_styles.
- AutoCAD: plot_pdf (layout or model space, DWG To PDF.pc3).
- Not possible through the Civil 3D .NET API: creating parcels and grading objects (read-only / not exposed). Grade pads with feature lines used as surface breaklines instead.

## 0.6.0
- Civil 3D: profile_view_create, profile_view_add_parts, sample_lines_create, labels_add, surface_add_breaklines, surface_add_boundary, surface_volume_create, feature_line_create, curved pressure pipes (`through`); reads list_profile_views, list_sample_lines, list_feature_lines, get_surface_volume, corridor regions and surfaces.
- AutoCAD: draw_leader, draw_table, horizontal / vertical dimensions, block attributes (draw_block, attribute_set), block_define, linetype in entity_set, layout_create, xref_attach, drawing_save (in place, copy, DXF); read list_layouts.
- Fix: structure rim and sump levels now stick (automatic surface / depth control is switched off when a level is given).

## 0.5.0
- AutoCAD features: list_entities (geometry), list_blocks; draw_circle, draw_arc, draw_mtext, draw_hatch, draw_block, draw_dimension; entity_copy, entity_rotate, entity_scale, text_set; colour on all draw operations.
- v0.4 verified live in Civil 3D 2027 (all edit stages pass).

## 0.4.0
Review fixes
- Replies containing NaN/Infinity (e.g. cover without a surface) no longer fail as "invalid JSON request".
- Removal of networks was matched by name in the audit log only (wrong drawing / reused name could pass); replaced by the general edit path.
- Plans held live part objects across calls; edits now resolve everything inside their own transaction.
- Read transactions are committed instead of aborted; results are fully materialised before the transaction ends.
- Request parsing separated from execution; clearer errors; idle connections time out; one queue timeout instead of per-method special cases.
- Version in one place (BridgeInfo.cs), checked against PackageContents.xml by the smoke test.
Organisation
- Plugin split into Bridge / Core / Read / Edit; Windows Forms isolated in Ui.cs; shared lookups and parameter parsing.
- Server split into server / catalog / bridge_client / qa; tests moved to tests/; check_api.py replaced by tools/typecheck (real compiler) and tools/apitool.
Features
- One MCP tool `civil3d(action, params)`; optional split mode.
- One-time edit permission per Civil 3D session (dialog, MCPALLOW, MCPREVOKE).
- `edit` with 30 operations, single transaction per batch, `dry_run`.
- New reads: get_objects, list_cogo_points, list_styles, list_structures, list_gravity_parts, list_pressure_appurtenances, list_pipe_runs, get_edit_permission, list_actions.

## 0.3.0
Pressure network creation with plan/apply and a dialog per batch.

## 0.2.0
Read-only bridge: networks, surfaces, alignments, profiles, corridors, geometry queries.
