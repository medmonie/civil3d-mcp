# File export formats: what Civil 3D 2024-2027 can write without a dialog, and what the MCP exposes

Checked against `medmonie/civil3d-mcp` at v0.30.0 (commit 3e820af, 2026-12-08). Research only, no code changed.

## 1. Correction first: DXF export already exists

`drawing_save` with `format: "dxf"` and a `path` calls `Database.DxfOut(path, 16, DwgVersion.Current)` after the batch commits
(`plugin/Edit/DocumentOps.cs:98`, catalog `server/catalog.py:616`, CHANGELOG since the first AutoCAD batch). Its limits:
current DXF version only (2018 format), ASCII only, precision fixed at 16, and only the whole drawing.

## 2. What the MCP writes today

| Output | Tool | API call | Dialog-free |
|---|---|---|---|
| DWG save / Save As | `drawing_save` | `Database.SaveAs(path, true, DwgVersion.Current, ...)` | Yes |
| DWG copy (open drawing keeps its name) | `drawing_save copy:true` | `Database.Wblock()` + `SaveAs` | Yes |
| DXF (whole drawing, 2018) | `drawing_save format:dxf` | `Database.DxfOut` | Yes |
| PDF, one layout / multi-sheet / one per layout | `plot_pdf` | `PlotEngine` with `DWG To PDF.pc3` | Yes |
| PDF, mixed paper sizes in one file | `publish_pdf` | `Publisher.PublishExecute` (DSD) | Yes |
| Point files (.txt .csv .pnt .xyz .nez ...) | `points_export` | Civil point file formats | Yes |
| Material quantity report (.html .xml .txt .csv) | `quantity_report` | QTO report through XSL | Yes |
| Corridor transitions CSV | corridor QTO `export_csv` | `ExportTransitions` | Yes |
| Styles to a .dwg / .dwt | `style_transfer direction:export` | `StyleBase.ExportTo` + `SaveAs` | Yes |

(`corridor_feature_line_export`, `corridor_points_export`, `corridor_solids_export` create objects in the drawing, not files.)

## 3. Gap table

Effort: S = under a day, M = a few days, L = a week or more. "Cmd line" means the only route is a command sent with
`SendStringToExecute`, which needs a change to `command_run` because it currently lets no client text (such as a path)
reach the command line.

| # | Format | Route / API | Dialog-free? | In MCP? | Effort | Value |
|---|---|---|---|---|---|---|
| A | DWG / DXF in older versions (2000, 2004, 2007, 2010, 2013) | `Database.SaveAs(path, DwgVersion.AC1027)`, `Database.DxfOut(path, precision, DwgVersion.AC1015...)` | Yes | No (Current only) | S | High: consultants and authorities still ask for 2013/2010 |
| B | DWG / DXF of selected objects only | `Database.Wblock(ObjectIdCollection, basePoint)` then `SaveAs` / `DxfOut` | Yes | No (whole drawing) | S | High |
| C | PNG / JPG of a layout or model window | `PlotEngine` with `PublishToWeb PNG.pc3` / `PublishToWeb JPG.pc3` (same code path as `plot_pdf`) | Yes | No | S | High |
| D | Screenshot of the current view (lets the AI client see the drawing) | `GraphicsSystem.View.GetSnapshot(Rectangle)` returns a Bitmap, save as PNG | Yes | No | S | Very high for Claude / ChatGPT / Gemini visual checks |
| E | Surface to DEM (GeoTIFF) | `TinSurface.ExportToDEM(file, csCode, gridSpacing, ExportDetermineElevationType[, bool, float])` | Yes | No | S | Medium-high (GIS, flood models) |
| F | Surface to XYZ / STL / OBJ | No Civil API; write from `TinSurface.GetTriangles()` / points | Yes (own writer) | No | S-M | Medium (3D print, visualisation, HEC-RAS terrain) |
| G | LandXML 1.2 (surfaces, alignments, profiles, pipe networks, points) | No API. Civil 3D's Export to LandXML is dialog-only (Prospector / Output tab). Must be written by the plug-in from API data | Yes (own writer) | No (roadmap #11 open; import done) | L (phase it) | Very high: Bentley (OpenRoads, SewerGEMS), machine control, authorities |
| H | DWF / DWFx | `Publisher.PublishExecute` with DSD sheet type DWF/DWFx, or `PlotEngine` with `DWF6 ePlot.pc3` / `DWFx ePlot (XPS Compatible).pc3` | Yes | No | S | Low-medium |
| I | AutoCAD tables / network schedules to CSV | Read `Table` cells through the API, write CSV | Yes (own writer) | No | S | Medium |
| J | Shapefile, SDF, MIF/TAB, GML (AutoCAD geometry + object data) | Map 3D API (Civil 3D includes Map 3D): `HostMapApplicationServices.Application.Exporter`, `Init("SHP", path)`, `SetStorageOptions`, `Export(true)` | Yes | No | M | Medium (GIS hand-over). Civil objects must first be exported to polylines; format names other than SHP are undocumented |
| K | Plain AutoCAD DWG with Civil objects exploded (for non-Civil recipients) | `-EXPORTTOAUTOCAD` command (prompts on the command line) | Cmd line | No | M | High. Verify live that the hyphen version runs in Civil 3D 2024-2027 (Civil's own ExportCivil3dDrawing shows a dialog) |
| L | DGN | `-DGNEXPORT` command | Cmd line | No | M | Medium (Bentley clients) |
| M | eTransmit package (.zip with xrefs, fonts, pc3) | `-ETRANSMIT` command | Cmd line | No | M | Medium |
| N | STL / SAT / FBX / 3D DWF / NWC of solids | `STLOUT`, `ACISOUT`, `FBXEXPORT`, `3DDWF`, `NWCOUT` with `FILEDIA=0` and a selection | Cmd line, fragile | No | M | Low (corridor solids to Navisworks is the only strong case) |
| O | IFC 2x3 / 4 / 4.3 | `IFCEXPORT` only; dialog (project number, files, options); no documented command-line form; surfaces, corridors and networks must be solids first | No | No | Not feasible now | High demand, but no headless route |
| P | Storm and Sanitary (.inp / .stm), InfraWorks IMX, Civil SDF export, Reports Manager | Dialog-only commands, no API | No | No | Not feasible | Skip (SewerGEMS already covers hydraulics) |

## 4. Recommended order

1. **A + B in one change to `drawing_save`**: add `version` (2000-2018) and `handles` (Wblock of a selection) for DWG and DXF. Small, no risk, closes the DXF question fully.
2. **D + C, an image tool**: `view_snapshot` (screen PNG for the AI client) and `plot_image` (PNG/JPG through the existing plot code). Biggest gain for AI-driven checking.
3. **E + F, surface files**: `surface_export` with `format: dem | xyz | stl | obj`.
4. **G, LandXML writer, in phases**: surfaces first, then alignments + profiles, then gravity pipe networks. Note: the roadmap expected the command runner to unblock LandXML export (#76 -> #11); it cannot, because the export is dialog-only.
5. **I + H**: table CSV and DWF/DWFx (cheap reuse of existing code).
6. **J**: SHP through the Map 3D Exporter.
7. **K, L, M**: extend `command_run` with a validated path argument (full path, allowed folder per FilePolicy, quoted, no `;` or newline), then add `-EXPORTTOAUTOCAD`, `-DGNEXPORT`, `-ETRANSMIT`, each verified live on 2024, 2025 and 2027 first.
8. **Not planned**: IFC, SWMM/STM, IMX, Reports Manager (dialog-only).

## Sources

- Civil 3D API: TinSurface.ExportToDEM https://help.autodesk.com/cloudhelp/2022/ENU/Civil3D-API/files/html/a5752b4b-0443-9830-c4df-b07717df59a6.htm
- Export To LandXML dialog (no command-line form): https://help.autodesk.com/cloudhelp/2025/ENG/Civil3D-UserGuide/files/GUID-062994EF-0B50-4ABE-8D2F-40C1AC4FB979.htm
- IFCEXPORT steps (dialog) 2027: https://help.autodesk.com/cloudhelp/2027/ENG/Civil3D-UserGuide/files/GUID-CB33335C-7629-4067-AA69-6716832A2162.htm
- IFC: Civil objects must be solids: https://help.autodesk.com/cloudhelp/2025/ENU/Civil3D-UserGuide/files/GUID-C5C9DEEE-2C46-4094-B350-05829C1ED5DC.htm
- Map 3D Exporter to SHP: https://developer.aliyun.com/article/368148
- Export to AutoCAD, command-line version: https://resources.imaginit.com/how-tos/autocad-2023-when-using-export-to-autocad-only-the-command-line-version-is-available
- View snapshot to bitmap: https://forums.autodesk.com/t5/net-forum/create-a-bitmap-file-from-the-current-dwg/td-p/3720650
- DWG to PNG via plot API: https://forums.autodesk.com/t5/net-forum/convert-the-dwg-to-png-image-using-plot-api/m-p/13610579

Caveat: ExportToDEM pages checked are the 2020-2022 API reference; confirm the member in the 2024/2025/2027 AeccDbMgd by reflection before coding.
