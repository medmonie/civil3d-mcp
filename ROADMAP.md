# Roadmap

This file has two parts: what the Civil 3D MCP does today (v0.16.0), and what could be added next, with an effort estimate and a priority for each item.

**Effort** (one developer, including the live test in Civil 3D):

| Size | Meaning |
|---|---|
| S | under 1 day |
| M | 1–3 days |
| L | 1–2 weeks |
| XL | more than 2 weeks, or depends on an API Autodesk does not expose yet |

**Priority** for an infrastructure design office (sewer, water, roads):

| Priority | Meaning |
|---|---|
| P1 | High value, unblocks real project work. Do next. |
| P2 | Useful, saves time on common tasks. |
| P3 | Nice to have, niche, or blocked by the Civil 3D API. |

---

## 1. What it does today (v0.28.0)

94 read actions and 206 edit operations, plus SewerGEMS / WaterGEMS imports and plan & profile sheets, all through one tool (`civil3d`). Edits run as a single transaction: if anything fails, nothing is changed. A dry run executes and rolls back. Each edit names the drawing it is for and carries a request ID, so it cannot land in the wrong drawing or run twice. Editing needs permission per drawing (`MCPALLOW` or the dialog). Works with Claude, ChatGPT desktop and Codex; ChatGPT in a browser connects read-only. Full parameter list: [docs/ACTIONS.md](docs/ACTIONS.md).

| Area | Read | Create / edit |
|---|---|---|
| **Drawing (AutoCAD)** | Drawing info, layers, entity counts, selection, objects by handle, entities by type/layer, blocks, layouts | Layers. Move, copy, rotate, scale and erase objects. Lines, polylines, points, circles, arcs, text, mtext, hatches, dimensions (all types), leaders, tables, construction lines, multilines, 2D solids (in model space or on a layout). Edit geometry: offset, explode, join, mirror, break, extend, polyline vertices, arrays; draw order; text, hatch and table edits; lineweight, transparency, plot style. Blocks and attributes, blocks from other drawings, dynamic blocks. Save / save as |
| **Sheets and set-up (AutoCAD)** | Viewports, named views, xrefs, styles, layer states, annotation scales, page setups, block properties | Layouts from templates, page setups, viewports, named views, title blocks, **PDF: one layout, multi-sheet, one per layout, or mixed paper sizes in one PDF (Publish)**. Layer overrides per viewport. Text / dimension / multileader styles, linetypes, annotation scales, layer states, purge. Xrefs (attach / overlay, clip, reload, detach, bind), PDF and image underlays |
| **Terrain** | Surfaces (with elevation and volume), COGO points, feature lines, parcels | COGO points, point groups with custom queries and groups of groups. TIN surfaces from points, point files, breaklines and boundaries; definition operations enabled / reordered / removed. Volume surfaces, feature lines, rebuild |
| **Alignments and profiles** | Alignments, station ↔ point, profiles, profile elevation, profile views, sample lines, section views | Alignments with curves; edit an existing alignment's geometry by PI. Profiles from PVIs or from a surface. Profile views (style, ranges, bands), stacked views, parts shown in views, per-view overrides and hatch areas, superelevation views. Sample lines, section views, section view group plot style / label sets / layout |
| **Corridors** | Corridors, assemblies, transitions, regions with overridden stations, codes, pay items | Assemblies, corridors, corridor surfaces, rebuild, parameter transitions (CSV in / out), feature-line baselines, region matching, pay items, quantity reports |
| **Gravity networks** | Networks, pipes, structures, parts lists | Networks, pipes and structures (named), edit parts, add families to parts lists, labels |
| **Pressure networks** | Networks, pipes, fittings, appurtenances, pipe runs, part sizes | Networks, parts, pipe runs with cover, edit parts, labels |
| **Styles and presentation** | Styles of every kind, and what a style contains | Label styles (create and edit components), any style value by path (`style_set`), display / hatch components per view, styles copied from / to templates, Civil 3D label edits, network styles, alignment label sets, profile view setup, band sets on views, band height |
| **QA** | Layer naming check, default-name check | — |
| **SewerGEMS import** | `sewergems_check` validates the export | `sewergems_import`: network with SewerGEMS names and inverts, one alignment + ground profile + profile view per line, plan styling, LISP-style band table |

**Known Civil 3D API limits.** Autodesk's .NET API offers no way to do these, so the MCP can't either:

- Create gradings or parcels.
- Define what a band style labels.
- Set the text of band titles.

---

## 2. What can be added

Effort and priority for each item. **Why** says what it saves or unblocks.

### P1 — do next

| # | Feature | Effort | Why / notes |
|---|---|---|---|
| 1 | ~~Bill of quantities export~~ | → skill | Design work, not MCP: done by the client (a separate skill) from `list_pipes`, `get_part_data`, `pipe_ground_profile`. |
| 2 | ~~Trench and excavation quantities~~ | → skill | Same: computed by the client from `pipe_ground_profile` / `get_sections` and the project's trench detail. |
| 3 | ~~Sewer design checks report~~ | → skill | Same: the client compares MCP facts with the code or project criteria. The data it needs was added in 0.16. |
| 4 | ~~WaterGEMS import~~ | done | Done in 0.11.0. Next: exact PVC parts once the parts list has them, hydrant branches, reducers and crosses. |
| 5 | ~~**Civil 3D 2024 / 2025 support**~~ ✅ 0.12 | M–L | Done: one DLL per release (2024, 2025, 2027). 2026 still to build and test (.NET 8, same as 2025). |
| 6 | ✅ 0.25 **Band table refresh** | S | Redraw the LISP-style band table for one line after the network or ground changes, without re-importing. |
| 7 | ~~Crossing and clearance check~~ ✅ 0.15 | M | `network_interference` gives the distance between pipes of two networks (gravity or pressure); the minimum is the client's criterion. |
| 8 | ✅ 0.25 **SewerGEMS model vs drawing check** (`model_compare`, SewerGEMS and WaterGEMS) | M | After an import, compare the drawing's network (names, inverts, sizes, lengths) with the export and list differences, so later edits in Civil 3D can be checked against the model. |

### P1 — sheets and AutoCAD (done in 0.13, pending live test of each)

| # | Feature | Effort | Why / notes |
|---|---|---|---|
| 27 | ✅ 0.13 **Viewports** | M | Create and change viewports on a layout: size, position, scale (1:500…), centre or model window, rotation, lock, layers frozen per viewport. |
| 28 | ✅ 0.13 **Named views** | S | Save a model-space area as a view; build a viewport from it. |
| 29 | ✅ 0.13 **Title block from a file** | S | Bring a block (or a whole DWG) in from another file, place it on a layout and fill its attributes (title, sheet number, revision). Draw operations take a `layout` so text and blocks can go on paper space. |
| 30 | ✅ 0.13 **Layout from a template** | M | Copy a layout with its page setup, title block and viewports from a .dwt / .dwg; set device, paper, plot style and scale of a layout. |
| 31 | ✅ 0.13 **Multi-sheet PDF** | M | Several layouts into one PDF, or one PDF per layout, each with its own page setup. |
| 32 | ✅ 0.13 **AutoCAD styles** | M | Text styles, dimension styles, multileader styles, linetypes from .lin files, annotation scales. |
| 33 | ✅ 0.13 **Layer states, purge** | S | Save / restore layer states; purge unused layers, blocks, styles and linetypes. |
| 34 | ✅ 0.13 **Xrefs and underlays** | M | List xrefs with status; reload, detach, bind. Attach PDF and image underlays. |
| 35 | ✅ 0.13 **Dynamic blocks** | S | Read and set dynamic block properties (visibility, distances, flip). |

### P2 — sheets and AutoCAD, next

| # | Feature | Effort | Why / notes |
|---|---|---|---|
| 36 | ~~Plan and profile sheets~~ ✅ 0.14 | L | Frames along an alignment, one layout per frame with a rotated plan viewport and the matching profile view, match lines. Replaces #9 with an MCP-native version (Civil 3D's Plan Production is only partly in the API). |
| 37 | ✅ 0.26 **Sheet index table** (`sheet_index_table`) | S | Sheet number, title and revision across layouts, drawn as a table. |
| 38 | **Fields and data tables** (fields ✅ 0.24) | M | Fields in text done (`draw_field_text`: file name, dates, author, title, layout or any field). Open: coordinate and other tables built from object data (pipe schedules exist since 0.15). |
| 39 | **Geolocation / coordinate system** ✅ 0.23 | S | Read and set the drawing's coordinate system; convert to / from longitude-latitude. |
| 40 | ~~**Audit**~~ ✅ 0.24 | S | `command_run audit` / `audit_fix` (#76). |
| 46 | ✅ 0.27 **Multi-sheet PDF with mixed paper sizes** (`publish_pdf`) | M | AutoCAD's plot engine puts only same-size sheets in one PDF; Autodesk points to the Publish API (DSD) for mixed A1 / A0 sets. |
| 47 | ✅ 0.26 **"Fit to paper" for a layout PDF** | S | `page_setup_set scale: "fit"` on a layout did not change the PDF in the live test (an A0 layout on A1 paper stayed 1:1). Cause: the "Layout" plot area is the paper itself; "fit" now plots the layout extents, and `plot_pdf` re-applies the layout scale after switching to the PDF device. |

### Civil 3D, added (done in 0.15)

| # | Feature | Effort | Priority | Done |
|---|---|---|---|---|
| 41 | ✅ 0.15 **Pipe and structure tables** | S | P2 | `network_table`: pipe, structure and pressure-pipe schedules drawn as AutoCAD tables. Civil 3D's own network tables are not in the .NET API, so the table is a snapshot: draw it again after changes. |
| 42 | ✅ 0.15 **Point files, point groups, description keys** | M | P2 | `points_import` (any point file format of the drawing, into a point group), `point_group_create` (queries with wildcards and ranges), `description_key_create`; reads `list_point_groups`, `list_point_file_formats`, `list_description_keys`. |
| 43 | ✅ 0.15 **Surface analysis** | M | P2 | `surface_analysis_set` (elevation, slope and slope-arrow ranges with colours, shown through a surface style), `surface_waterdrop`, `get_surface_analysis` (ranges, watersheds). Cut / fill: `surface_volume_create`. |
| 44 | ✅ 0.15 **Alignment from polyline, intersections, superelevation** | M–L | P2 | `alignment_from_polyline`, `alignment_offset_create`, `get_superelevation`, `superelevation_slope_set`, `list_intersections`. Creating intersections and calculating superelevation are commands only (not in .NET). |
| 45 | ✅ 0.15 **Interference check and hydraulic grade line** | M | P2 | `network_interference` (distances between pipes of two networks, gravity or pressure, or within one), `hgl_set`, `network_hgl` (HGL next to crown and rim; facts only since 0.16). Structures are not part of the clearance check yet. |

### MCP data access (0.16)

| # | Feature | Done |
|---|---|---|
| 48 | ✅ 0.16 **Facts-only reads** | `network_hgl`, `network_interference` and the WaterGEMS import no longer carry design limits. |
| 49 | ✅ 0.16 **Part data and user properties** | `get_part_data`, `list_user_properties`, `get_user_property_values`. |
| 50 | ✅ 0.16 **Section data** | `get_sections`, `get_corridor_section`. |
| 51 | ✅ 0.16 **Surface sampling** | `sample_surface`, `pipe_ground_profile`. |
| 52 | ✅ 0.22 **Selection and view control** | `show_objects`: select and zoom to objects (or a window) so the client can show what it found. |
| 53 | ✅ 0.19 **Corridor feature lines and codes along a station range** | `get_corridor_feature_lines`. |
| 54 | ✅ 0.17 **Earthwork / material quantities** | `material_list_create`, `get_material_volumes`. |
| 55 | ✅ 0.17 **Vertical curves** | Curves in `profile_create`, `profile_pvis_set`, `get_profile_geometry`. |
| 56 | ✅ 0.17 **Full alignment geometry** | Spirals, station equations, design speeds, widenings, `get_alignment_geometry`. |
| 57 | ✅ 0.17 **Connected alignments** | `alignment_connected_create` (curb returns). |
| 58 | ✅ 0.17 **Feature line editing** | `feature_line_edit`, `get_feature_line`. |
| 59 | ✅ 0.17 **More labels** | `labels_place` (station-offset, geometry, surface, parcel, profile, note). |
| 60 | ✅ 0.17 **Several profile views** | `profile_views_create`. |
| 61 | ✅ 0.17 **User-defined property definitions** | `udp_create`. |
| 62 | ✅ 0.17 **Point export** | `points_export`. |
| 63 | ✅ 0.18 **Derived profiles** | `profile_derive` (corridor feature line, offset at a slope, static copy). |
| 64 | ✅ 0.18 **Corridor detail** | `corridor_baseline_add`, `corridor_region_edit`, `corridor_surface_set`. Slope patterns in 0.19. |
| 65 | ✅ 0.18 **Surface extraction** | `surface_extract`. |
| 66 | ✅ 0.18 **Network extras** | `pipe_curved_add`, `part_swap`, `parts_to_section_views`, `pressure_run_edit`. |
| 67 | ✅ 0.18 **Section volume tables** | `section_volume_tables`. |
| 68 | ✅ 0.19 **Next from the API review** | `corridor_feature_line_export`, `corridor_points_export`, `get_corridor_targets` / `corridor_targets_set`, `corridor_slope_pattern_add`, `corridor_solids_export`, `surface_definition_add`, `surface_create_from`, `surface_snapshot`, `surface_solids_create`, `catchment_create` / `list_catchments`. |

### API gap packages (from `docs/API_GAP_0.23.md`, 28 Nov 2026)

In the Civil 3D .NET API but not yet in the MCP. About 190 of 995 Civil types are used; these are the gaps that matter.
Packages are in the suggested order.

| # | Package | Effort | Priority | What it adds |
|---|---|---|---|---|
| 69 | ✅ 0.24 **Gravity network edit pack** | M | P1 | Edits after an import without re-importing: break a pipe with a new structure (`Network.BreakPipe`), move parts between networks, disconnect / reconnect, adjust a pipe end, regrade holding the start or end (`SetSlopeHoldStart/End`), resize structures by pipe depths, flow direction. Read `network_trace` (`FindShortestNetworkPath`: upstream / downstream between two parts), connected catchments, Civil 3D's own min / max cover flags (facts only). |
| 70 | ✅ 0.24 **Write user-defined property values; parcel edits** | S | P1 | `udp_set` for COGO points and parcels (`SetUDPValue`; definitions and reads exist since 0.16 / 0.17). Parcel number, address, tax ID, style. Point groups: delete, lock / unlock points, pending changes. |
| 71 | ✅ 0.24 **Allowlisted `property_set`** | S–M | P1 | One operation for single Civil setters not covered elsewhere (pipe flow direction, sump depth, alignment reference station and station index, profile update mode, corridor maximum triangle side, region lock mode ...), limited to an allowlist and reported before / after. Closes many small gaps at once; `object_set` stays for name, style, layer. |
| 72 | ✅ 0.24 **Import provenance (XData)** | S–M | P1 | Write the SewerGEMS / WaterGEMS element ID and import run on every created object (XData / Xrecord), and read it back. Makes #6 band table refresh and #8 model vs drawing reliable instead of name-matched. |
| 73 | ✅ 0.24 **Pressure run edit pack** | M | P1 | `PressurePipeRun.Break`, remove a bend at a PI or vertical bend at a PVI, follow / reset the reference profile, vertical offset type. WaterGEMS follow-ups: reducers, crosses, hydrant branches. |
| 74 | ✅ 0.24 / 0.26 **Labels pack** | M | P2 | Spanning pipe labels (plan and profile), crossing pipe profile labels (pressure all versions; gravity 2027 only), pipe / structure / pressure part section labels, depth and offset-elevation labels in profile and section views, alignment label sets (stations, PI, geometry points, design speed, superelevation, equations), profile, sample-line and section label groups, parcel segment, catchment and flow-segment labels. |
| 75 | ✅ 0.24 **TIN surface editing** | M | P2 | Add / delete lines, swap edges, add / move / delete vertices, set vertex elevations, raise the surface; simplify, smooth (NNI, kriging), minimise flat areas; masks. Reads: triangles, triangle at a point, vertices inside a polyline. For survey surface clean-up. |
| 76 | ✅ 0.24 (first step) **Command runner (allowlisted)** | L | P2 | A fixed list of Civil 3D / AutoCAD commands run with an UNDO mark, verified afterwards and audited, with its own receipt (it cannot join the single-transaction rollback). Unblocks LandXML export (#11), data shortcuts (#13), mass haul (#20), grading by command (#24), AUDIT (#40), Publish (#46) and Civil 3D's own network / point / parcel tables. |
| 77 | ✅ 0.24 (part) **Alignments, profiles and corridors, more** | M | P2 | Alignment: starting chainage (reference point and station), reverse, copy to site, polyline from alignment; stations at intervals / geometry points, distance to alignment, cross slope at a station. Profile: update mode, grade at a station. Profile views: split views, stacked views, station / elevation at a point. Superelevation view. Corridor: baseline transitions, region match, link / shape code lists; QTO pay items and quantity reports. |
| 78 | ✅ 0.24 **Read existing Plan Production and Civil tables** | S | P2 | View frame groups, view frames, match lines and existing Civil 3D tables of the drawing (create is not in the API). |
| 79 | ✅ 0.24 (part) **AutoCAD extras** | S each | P2 | Fields in text (#38), groups, wipeouts, splines and ellipses, layer filters, Excel-linked tables (`DataLink`); Publish (#46) needs `Publisher` / DSD. |
| 80 | ✅ 0.24 (compact) / 0.26 (standard level, resources) **Tool description through MCP resources** | M | P2 | Move parameter signatures from the 43 KB tool description to MCP resources / `help` (about 11,000 tokens per message today); optionally expose drawing state as a resource. |

**Done in 0.24 and still open** (live-tested on Civil 3D 2027: `tests\results\v024a.txt` 58 checks,
`v024b.txt` 41 checks):
- #70 `parcel_set` is coded but not live-tested (a test drawing has no parcels and the API cannot create them).
- #74: the rest came in 0.26 (`section_labels_add`, `section_view_label_add`, `profile_labels_add`,
  `crossing_pipe_labels_add` 2027 only, `catchment_labels_add`, `segment_labels_add`, more groups in
  `alignment_labels_add`); `run_v026.bat` builds a crossing fixture: `crossing_pressure_labels_add` now live-tested. 40 / 40 live on 2027.
- #76 first step: an allowlist of command-line commands without dialogs (audit, purge, regen, zoom). LandXML export,
  data shortcuts and Publish open dialogs and are still open.
- #77 open: baseline transitions, region match, QTO pay items and reports, superelevation view, stacked profile views.
  Split profile views are `property_set` settings, not live-tested.
- #79 open: layer filters, Excel-linked tables (`DataLink`), Publish (#46).
- #80: 0.24 compact mode (`C3D_MCP_COMPACT=1`, names only, about 12 %); 0.26 standard level by default (required
  parameters + start of summary, 57 % of the full description), `C3D_MCP_FULL=1` for the old one, and MCP resources
  `civil3d://help`, `civil3d://help/{topic}`, `civil3d://drawing`. After 0.28.1: an index by default (names + required
  parameters, about 13 KB, a third of the standard level), help by group title, `C3D_MCP_STANDARD=1` for the 0.26 level.
  Client check (Claude Desktop, Codex split, ChatGPT) pending.

### AutoCAD and style packages (from `claude/AUTOCAD_STYLE_GAP_0.26.md`, 1 Dec 2026) - v0.27

| # | Package | Effort | What it adds |
|---|---|---|---|
| 81 | ✅ 0.27 **Text, labels, alignment geometry (A)** | M | `text_set` rotation / position / justification / style / width factor / oblique / MTEXT width, spacing, mask; `label_set` for Civil 3D labels (rotation, location, flip, reverse, pin, leader, style, text overrides, reset); `alignment_geometry_edit` by PI (move, curve radius / spirals, insert, delete, replace) keeping the alignment and its stationing. |
| 82 | ✅ 0.27 **Generic style editor (B)** | M | `style_set` (any settable value of a style by path, listed by `get_style`: profile / section view graph, axes, ticks, titles, grid; surface contours; point markers; label style properties), `style_display_set` (display and hatch components per view), `label_style_edit`, `style_transfer` (import / export styles with a template). |
| 83 | ✅ 0.27 **Geometry editing (C)** | M | `entity_offset`, `entity_explode`, `entity_join`, `entity_mirror`, `curve_break`, `curve_extend`, `polyline_edit`, `entity_array`. |
| 84 | ✅ 0.27 **Properties and display (D)** | S-M | `entity_set` lineweight / linetype scale / transparency / plot style; `draw_order`; `layer_viewport_set`; `hatch_set`; `table_set`. |
| 85 | ✅ 0.27 **Publish (E)** - closes #46 | M | `publish_pdf`: layouts of different paper sizes in one PDF through AutoCAD's Publish (DSD + `Publisher.PublishExecute`). |
| 86 | ✅ 0.27 **Drafting extras (F)** | S-M | Radial, diametric, angular, arc length, ordinate and rotated dimensions; `draw_xline`, `draw_mline`, `draw_solid`; xref overlay, rotation and scale; `xref_clip`. |

Still open from the scan: UCS, layer filters, `DataLink`, annotative scales on objects, block redefine / attribute sync, multiline styles (create), drawing ambient settings (precision / units).

**Version gating.** 38 API types and several members exist in 2027 but not in 2024 (catchment runoff models,
`CrossingPipeProfileLabel`, pressure-part overrides in profile views, `Alignment.TrackDistanceToAlignment`,
`FeatureLine.Reverse`, `Pipe.ManningCoefficient` ...). Anything built on them needs a version check; 2025 is still to be
diffed.

### Corridor, quantity, network and sheet pack (PHASES phase 3 + `claude/API_REMAINING_0.27.md` tier 1, 4 Dec 2026) - v0.28

| # | Package | Effort | What it adds |
|---|---|---|---|
| 87 | ✅ 0.28 **Corridors and quantities (A)** | M | `corridor_transitions_set`, `corridor_baseline_set`, `corridor_region_edit` match / clear / overrides, `pay_items_set`, `quantity_report`, `section_view_group_set`, `profile_views_stacked_create`, `superelevation_view_create`; reads `get_corridor_transitions`, `get_corridor_regions`, `get_corridor_codes`, `get_pay_items`. |
| 88 | ✅ 0.28 **Networks and sheets (B)** | M | `profile_view_overrides_set`, `profile_hatch_set`, `label_group_member_set`, `surface_operations_set`; `point_group_create` custom query / groups of groups; `surface_definition_add` point files; reads `get_profile_view_overrides`, `get_label_group`, `get_surface_operations`. |

Not in the API: on / off switches for point group elevation and raw-description overrides.

### P2 — useful

| # | Feature | Effort | Why / notes |
|---|---|---|---|
| 9 | ~~Plan and profile sheets~~ | → #36 | Moved to the sheet section. |
| 10 | **CAD to network** | M | Turn polylines and blocks from a consultant's CAD into a gravity network, using block positions and attribute levels. |
| 11 | **LandXML import / export** | M | Surface import done in 0.19 (`surface_create_from`). Exchange surfaces, alignments and networks with other software and authorities. |
| 12 | ✅ 0.19 **Surface from contours / DEM** | M | Build a surface from contour polylines with their elevations, or from a DEM file. |
| 13 | **Data shortcuts** | M → L | Create and reference data shortcuts so a network or surface can be shared across drawings. Not in the referenced .NET assemblies (only the `DataShortcutKey` enums): needs the command runner (#76) or a separate data-shortcut assembly, still to be checked in the Civil 3D install folder. |
| 14 | ✅ 0.19 **Corridor targets** | M | Width and elevation targets (edge of pavement, ditch) from alignments, profiles and polylines. |
| 15 | ✅ 0.22 **Profile view labels for parts** | S | `profile_view_labels_add`: gravity pipe and structure labels, pressure pipe / fitting / appurtenance labels in a profile view; parts already labelled are skipped. |
| 16 | ✅ 0.22 **Earthwork volumes for corridors** | M | Material list EG vs corridor surface, then `get_material_volumes` with `from_station` / `to_station`. Corridor surfaces are now rebuilt after each corridor rebuild. |
| 17 | **Batch drawings** | M | Run the same read or QA action over every drawing in a folder, e.g. checking layer standards on a submittal set. |
| 18 | ✅ 0.25 **Block attribute round-trip test** | S | Live test of block definition, insertion and attribute editing (already coded, not yet tested live). |
| 19 | ✅ 0.25 **More QA checks** (`qa_checks`) | S each | Objects on layer 0, unreferenced styles, structures with no pipes, pipes with no end structure, out-of-date corridors and surfaces. |

### P3 — later or blocked

| # | Feature | Effort | Why / notes |
|---|---|---|---|
| 20 | **Mass haul** | L → blocked | Material lists and section volume tables are done (0.17, 0.18). `MassHaulLine` / `MassHaulView` have no public members: needs the command runner (#76). |
| 21 | **Automated tests on GitHub** | S | Run the smoke test (catalogue, docs, version) on every push. A live test still needs Civil 3D. |
| 22 | **Signed installer and update check** | M | Removes the Windows and Civil 3D trust prompts; tells you when a new release is out. |
| 23 | **Shared core with the Revit MCP** | L | One server package and one installer for Civil 3D and Revit. |
| 24 | **Grading** | XL | Not in the .NET API (`Grading` has no public members, no `GradingGroup`). A workaround through feature lines, the COM API or the command runner (#76) is possible but fragile. |
| 25 | **Parcel creation** | XL | Not in the .NET API. Only parcels drawn by a user can be read. |
| 26 | **Native band content** | XL | Bands can be attached and their height set, but not what they label. Use a template band style, or the drawn band table. |

---

## Suggested order

The MCP gives facts and actions; design checks, quantities and code compliance are done by the AI client (as skills
kept outside this repository) with the project's criteria.

1. **Edit what was imported:** #69 gravity network edit pack, #70 write user-defined properties, #71 `property_set`.
2. **Round-trips:** #72 import provenance, then #8 model vs drawing differences (facts) and #6 band table refresh.
3. **WaterGEMS follow-ups and sheets:** #73 pressure run edits, #74 labels pack.
4. **Survey and roads:** #75 TIN editing, #77 alignment / profile / corridor extras.
5. **Beyond the .NET API:** #76 command runner, then #11 LandXML export, #13 data shortcuts, #20 mass haul.
6. **Reach:** #5 Civil 3D 2026 (2024 / 2025 done in 0.12); #80 smaller tool description.

Effort figures are estimates. Anything marked XL depends on what Autodesk adds to the API.
