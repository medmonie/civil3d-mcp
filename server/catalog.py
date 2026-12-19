"""The catalogue of everything the AI client can ask Civil 3D to do.

This file is the single place for the WORDING the AI client sees (action names, what they do, their parameters).
The behaviour lives in the plugin; `help` and the tests compare the two so they cannot drift apart silently.
docs/ACTIONS.md is generated from this file (tools/gen_docs.py).

Each entry: name -> (summary, {parameter: description}).  A parameter ending in '?' is optional.
The groups mirror the plugin sources: plugin/Read/<Group>Read.cs and plugin/Edit/<Group>Ops.cs.
"""
from __future__ import annotations

Entry = tuple[str, dict[str, str]]
Group = dict[str, Entry]

# Parameter descriptions that repeat.
XY = "[x,y]"
XYZ = "[x,y,z]"
PART = "name or handle; a name is looked up in 'network' (or every network when unique)"
ACI = "AutoCAD colour index 1-255"
LIMIT_200 = {"network_name?": "only this network", "limit?": "default 200"}
STYLE_KINDS = ("alignment | alignment_label_set | profile | profile_label_set | profile_view | section_view | marker | "
               "code_set | profile_view_band_set | surface | parcel | corridor | pipe | structure | point | point_label | "
               "feature_line | sample_line | pressure_pipe_label | pressure_fitting_label | pressure_appurtenance_label | "
               "gravity_parts_list | pipe_label | structure_label | band_profile_data | band_pipe_network | "
               "band_horizontal_geometry | band_vertical_geometry | assembly | alignment_major_station_label | "
               "alignment_minor_station_label | alignment_geometry_point_label | alignment_station_equation_label | "
               "alignment_design_speed_label | alignment_superelevation_label | alignment_cant_label | "
               "alignment_station_offset_label | alignment_line_label | alignment_curve_label | alignment_spiral_label | "
               "alignment_tangent_intersection_label | alignment_pi_label | alignment_vertical_geometry_point_label | "
               "section | section_view_band_set | superelevation_view | cant_view | mass_haul_view | mass_haul_line | "
               "link | shape | catchment | intersection | interference | match_line | view_frame | sheet | slope_pattern "
               "| projection | grading | building_site | survey_figure | section_label_set | band_sectional_data | "
               "band_superelevation | band_section_data | band_section_segments | general_note_label | general_line_label "
               "| general_curve_label | link_label | marker_label | shape_label | profile_major_station_label | "
               "profile_minor_station_label | profile_horizontal_geometry_point_label | profile_grade_break_label | "
               "profile_line_label | profile_curve_label | profile_view_depth_label | "
               "profile_view_station_elevation_label | section_view_grade_label | section_view_offset_elevation_label | "
               "projection_profile_view_label | projection_section_view_label | section_major_offset_label | "
               "section_minor_offset_label | section_grade_break_label | section_segment_label | "
               "section_corridor_point_label | sample_line_label | surface_contour_label | surface_slope_label | "
               "surface_spot_elevation_label | surface_watershed_label | parcel_area_label | parcel_line_label | "
               "parcel_curve_label | pipe_crossing_profile_label | pipe_section_label | catchment_area_label | "
               "catchment_flow_segment_label | intersection_location_label | view_frame_label | match_line_left_label | "
               "match_line_right_label | table_alignment_line | table_alignment_curve | table_alignment_spiral | "
               "table_alignment_segment | table_pipe | table_structure | table_point | table_parcel_area | "
               "table_parcel_line | table_parcel_curve | table_parcel_segment | table_section_view_material | "
               "table_section_view_total_volume | table_quantity_takeoff_material | table_quantity_takeoff_total_volume | "
               "table_surface_elevation | table_surface_slope | table_surface_contour | table_surface_direction | "
               "table_surface_watershed | table_surface_user_contour | table_surface_slope_arrow")

# --------------------------------------------------------------------------- read actions (never change the drawing)

READ_GROUPS: dict[str, Group] = {
    "Drawing (AutoCAD)": {
        "ping": ("Connection check: bridge version, Civil 3D version, active drawing, whether editing is allowed, the process id and any other running Civil 3D instances with the bridge (otherInstances; only one is the MCP target). "
                 "Answers within a few seconds even when Civil 3D is busy (e.g. the permission dialog is open): then busy: true "
                 "and the drawing details are left out.", {}),
        "get_drawing_info": ("Active drawing: path, units, object counts, the drawing target, and a fresh edit request UUID.", {}),
        "list_layers": ("Layers with on/frozen/locked/plot state, colour and xref flag.", {"limit?": "default 500"}),
        "count_entities": ("Count entities of model space (or a layout) by DXF type or by layer.",
                           {"group_by?": "'type' (default) or 'layer'", "layer?": "only this layer", "layout?": "a paper-space layout instead of model space"}),
        "get_selection": ("Objects the user has selected in Civil 3D: handle, type, layer, Civil name, extents.", {"limit?": "default 200"}),
        "get_objects": ("Describe objects by handle: type, layer, Civil name, extents.", {"handles": "list of handle strings"}),
        "view_snapshot": ("Look at the drawing: a PNG image of a model-space window, of objects (their extents plus a margin), of the "
                          "model extents (default) or of a paper layout, plotted on white paper with AutoCAD's PNG plotter and returned as "
                          "an image. Use it to check what an edit drew. Does not change the drawing; the plotted layout is made current "
                          "for the plot and switched back.",
                          {"window?": "[[x1, y1], [x2, y2]] model-space area", "handles?": "objects to frame",
                           "margin?": "around the objects, fraction of their size (default 0.1)",
                           "layout?": "a paper layout to show whole (default Model)", "width?": "pixels, 320-2400 (default 1280; the plotter's nearest size)"}),
        "file_info": ("Whether a file exists, its size and when it was last written; use it to check exports that finish after "
                      "the reply (autocad_export, nwc_export).",
                      {"path": "full path"}),
        "show_objects": ("Show the person objects in Civil 3D: select them (grips) and zoom to them, or zoom to a window. "
                         "Changes only the screen (view and selection), never the drawing. Objects on a layout make that layout current.",
                         {"handles?": "objects to show", "window?": "[[x1, y1], [x2, y2]] area to zoom to",
                          "select?": "select the objects (default true with handles); false clears the selection",
                          "zoom?": "zoom to them (default true)", "margin?": "space around them as a fraction of their size (default 0.1)"}),
        "list_entities": ("AutoCAD entities in model space with their geometry: lines, polylines (vertices; area and centroid when closed), circles, arcs, text, "
                          "mtext, points, block references (name, attributes), hatches, dimensions. Also inside a block definition "
                          "(block) and in another drawing on disk (path), read without opening it, e.g. a manhole or basin detail.",
                          {"type?": "DXF type, e.g. LINE, LWPOLYLINE, CIRCLE, ARC, TEXT, MTEXT, POINT, INSERT, HATCH", "layer?": "",
                           "window?": "[xmin, ymin, xmax, ymax]", "limit?": "default 100", "layout?": "a paper-space layout instead of model space",
                           "block?": "entities inside this block definition (block coordinates); nested blocks show as INSERT, read them the same way",
                           "path?": "full path of a .dwg / .dwt / .dxf to read instead of the open drawing (with layout or block too)"}),
        "list_blocks": ("Block definitions: name, attributes flag, number of references.", {"limit?": "default 500"}),
        "get_block_definition": ("One block definition: base point, units, description, explodable, uniform scale, dynamic, "
                                 "reference count, entity counts by type, nested blocks and every attribute definition (tag, prompt, "
                                 "default, position, height, flags). list_entities with block=<name> lists its geometry.",
                                 {"name": "block name"}),
        "list_layouts": ("Layouts (paper space tabs): name, tab order, plot device, paper size.", {}),
        "get_coordinate_system": ("The drawing's coordinate system: the zone code of Civil 3D's Drawing Settings with its "
                                  "description, category, projection, datum, unit and EPSG code; drawing and angular units; the "
                                  "transformation settings (grid scale factor, sea-level factor, rotation, reference points); "
                                  "AutoCAD's geographic location (design point, reference longitude / latitude, north direction) "
                                  "and CGEOCS. assigned is false when the drawing has no coordinate system.",
                                  {"wkt?": "also return the WKT definition (default false)"}),
        "list_coordinate_systems": ("Coordinate systems of Civil 3D's library whose code contains a text: code, category, "
                                    "description, projection, datum, unit. Use it to find the exact code for "
                                    "coordinate_system_set (codes are Autodesk's own, e.g. UTM84-36N, not EPSG numbers).",
                                    {"contains?": "text in the code, e.g. \"UTM84-36\" or \"Egypt\"",
                                     "in_description?": "also search descriptions, categories and datums (slower; default false)",
                                     "limit?": "default 50, max 500"}),
        "transform_coordinates": ("Convert points between drawing coordinates and longitude / latitude through the drawing's "
                                  "geographic location (what AutoCAD's own GEO commands give for this drawing). Needs a "
                                  "coordinate system on the drawing.",
                                  {"points": "[[x,y] or [x,y,z], ...]; for to: drawing give [[longitude, latitude], ...] in degrees (max 5000)",
                                   "to?": "lonlat (default: drawing -> [longitude, latitude, elevation]) | drawing (lonlat -> [x, y, z])"}),
    },
    "Sheets and drawing set-up (AutoCAD)": {
        "list_viewports": ("Viewports on layouts: handle, position and size on paper, scale (1:N), model centre, twist, locked, frozen layers.",
                           {"layout?": "only this layout", "include_paper?": "also the layout's own paper-space viewport"}),
        "list_views": ("Named views: centre, size, twist.", {}),
        "list_xrefs": ("External references: name, path, status (resolved, unloaded, not found), nested, references.", {}),
        "list_cad_styles": ("AutoCAD styles and set-up of one kind, with the current one.",
                            {"kind": "text_style | dim_style | mleader_style | table_style | linetype | layer_state | annotation_scale | page_setup"}),
        "inspect_file": ("Read a drawing or template on disk without opening it: layouts (paper, viewports with scale and model "
                         "area), block references and text on each layout, xrefs, blocks with attribute tags, named views, page setups.",
                         {"path": "full path of a .dwg / .dwt / .dxf",
                          "limit?": "items listed in the whole reply (layout entities, blocks, views, page setups together), default 60; 'truncated' says what was cut",
                          "layout?": "only this layout"}),
        "get_block_properties": ("A block reference: block name, attributes, and dynamic block properties with their allowed values.",
                                 {"handle": "", "visible_only?": "default true"}),
    },
    "Terrain": {
        "list_surfaces": ("Surfaces: name, type, style, layer, out-of-date flag, min/max/mean elevation.", {}),
        "get_surface_operations": ("A surface's definition history in build order: kind (AddPoints, AddBreaklines, "
                                   "SwapEdge, ...) and whether each is enabled.", {"surface": ""}),
        "get_surface_elevation": ("Elevation of a TIN surface at (x, y).", {"surface_name": "", "x": "easting", "y": "northing"}),
        "get_surface_volume": ("Cut, fill and net volume of a TIN volume surface; with polygon, the volumes inside that polygon only "
                               "(of a volume surface, or of any surface against a datum elevation).",
                               {"surface_name": "", "polygon?": "[[x,y], ...] closed area (3 or more vertices)",
                                "datum?": "elevation to measure a non-volume surface against"}),
        "list_cogo_points": ("COGO points: number, name, easting, northing, elevation, description; filtered by numbers, point group, "
                             "raw description or window. fields: full adds full description, layer, styles (own and in effect), lock, "
                             "marker / label rotation, label visible / pinned, grid easting / northing, latitude / longitude, primary group, survey flag.",
                             {"numbers?": "[number or \"1-100\" range, ...]", "point_group?": "", "description?": "raw description, wildcards * ?",
                              "window?": "[xmin, ymin, xmax, ymax]", "fields?": "basic (default) | full", "limit?": "default 200"}),
        "get_feature_line": ("One feature line's vertices (PI and elevation points) with plan distance, elevation, grade in/out (%) "
                             "and curve radius, plus min/max elevation and grade.", {"handle?": "", "feature_line?": "name"}),
        "list_feature_lines": ("Feature lines: length, min/max elevation, points.", {"limit?": "default 200"}),
        "list_parcels": ("Parcels of every site: name, number, centroid, extents. Read only.", {"limit?": "default 500"}),
        "list_point_groups": ("Point groups: description, point count, query, style overrides.", {}),
        "sample_surface": ("Surface elevations in one call: at a list of points, or along a polyline / line (the surface's own "
                           "breakpoints, or every 'interval').",
                           {"surface": "", "points?": "[[x,y], ...] up to 20000", "slope?": "with points: also slope (%) and direction at each point",
                           "handle?": "polyline, line or arc to sample along",
                            "line?": "[[x1,y1],[x2,y2]] to sample along", "interval?": "m along the line; default: surface breakpoints"}),
        "list_user_properties": ("User-defined property classifications of COGO points or parcels, with each property's type and default.",
                                 {"kind?": "point (default) | parcel"}),
        "get_user_property_values": ("Values of user-defined properties of COGO points or parcels.",
                                     {"kind?": "point (default) | parcel", "classification?": "default: all", "numbers?": "point numbers",
                                      "names?": "parcel names", "limit?": "default 500"}),
        "list_point_file_formats": ("Point file formats available for points_import (name, extension, delimiter).", {}),
        "list_description_keys": ("Description key sets with their keys: code, format, point style, label style, layer.", {}),
        "get_surface_analysis": ("A surface's min/max/mean elevation and its analysis ranges: elevations, slopes and slope "
                                 "arrows (percent) with colours, and watersheds.", {"surface": ""}),
        "list_catchments": ("Catchment groups and catchments: area, perimeter, percent impervious, runoff coefficient, flow path "
                            "length, time of concentration, discharge point, surface, discharge structure.",
                            {"group?": "", "boundary?": "include boundary points", "flow_path?": "include flow path points", "limit?": "default 200"}),
    },
    "Alignments": {
        "list_alignments": ("Alignments (incl. the 'Pipe Run' alignments of pressure networks): type, site, length, stations.", {}),
        "alignment_station_to_point": ("Easting/northing of a station and offset (offset + = right).",
                                       {"alignment_name": "", "station": "", "offset?": "default 0"}),
        "alignment_point_to_station": ("Station and offset of a point.", {"alignment_name": "", "x": "", "y": ""}),
        "list_profiles": ("Profiles: type, PVI count, station range, min/max elevation.", {"alignment_name?": "only this alignment"}),
        "get_profile_elevation": ("Elevation and grade (%) of a profile at a station, with the station label.", {"alignment_name": "", "profile_name": "", "station": ""}),
        "profile_sheet_window": ("Station range and enclosing plan window for part of a profile view.",
                                 {"alignment_name": "", "profile_view": "", "x_min": "profile drawing X", "x_max": "profile drawing X"}),
        "list_profile_views": ("Profile views: alignment, style, station and elevation range, position in the drawing.", {}),
        "get_profile_view_overrides": ("Per-view settings of one profile view: each profile, gravity pipe/structure and pressure "
                                       "pipe/fitting/appurtenance shown, with its draw flag and override style; and its hatch areas. Network parts hidden "
                                       "in the view are not listed (Civil 3D drops them).",
                                       {"profile_view": ""}),
        "list_sample_lines": ("Sample line groups with the stations of their sample lines.", {"alignment_name?": "only this alignment"}),
        "list_section_views": ("Section views: alignment, sample line group, sample line, station.", {"limit?": "default 500"}),
        "get_superelevation": ("Superelevation of an alignment: curves and critical stations with the slope of each lane and "
                               "shoulder (percent).", {"alignment": ""}),
        "list_intersections": ("Corridor intersections: name, location, corridor, number of roads.", {}),
        "get_alignment_geometry": ("Every line, curve and spiral of an alignment in order: stations, length, start/end, bearing (clockwise from north) and angle from east; "
                                   "curves with radius, delta, PI, tangent, external, chord; spirals with A, radius in/out, SPI. "
                                   "Also station equations, design speeds, and the parent(s) of an offset or connected alignment.",
                                   {"alignment": ""}),
        "get_profile_geometry": ("PVIs of a profile (station, elevation, grades in/out in %) and its entities: tangents with grade, "
                                 "vertical curves (crest/sag) with length, K, grade change, high/low point; asymmetric lengths, radius.",
                                 {"alignment": "", "profile": ""}),
        "get_material_volumes": ("Areas and volumes of a sample line group's material lists (see material_list_create): at each "
                                 "sample line cut/fill (earthwork) or material area, incremental and cumulative volume, and totals. "
                                 "Civil 3D's own quantity results when it has computed them (source civil3d); otherwise surface "
                                 "materials are computed from the TINs across each sample line, average end area (source computed). "
                                 "Corridor earthwork: a material list with existing ground as base and the corridor surface as compare, "
                                 "then from_station / to_station for one stretch (totals cover only the sample lines in that range).",
                                 {"alignment": "", "group": "", "material_list?": "default: all", "step?": "sampling step across the line, default 0.25",
                                  "from_station?": "only sample lines from this station", "to_station?": "only sample lines up to this station"}),
        "get_sections": ("Ground sections at the sample lines of an alignment: each TIN surface sampled along each sample line (every "
                         "surface breakpoint) as [offset, elevation], offsets from the alignment (negative = left). Needs no sampled "
                         "sources or section views. Corridor sections: get_corridor_section.",
                         {"alignment": "", "group?": "sample line group, default: all", "from_station?": "", "to_station?": "",
                          "surfaces?": "TIN surfaces, default: the group's surface sources", "limit?": "sample lines, default 50",
                          "max_points?": "per section, default 500 (thinned beyond)"}),
    },
    "Corridors": {
        "list_corridors": ("Corridors: baselines with their regions and assemblies, corridor surfaces, out-of-date flag.", {}),
        "get_corridor_section": ("A corridor's section at a station (nearest frequency station): points with codes, offset and elevation "
                                 "to the baseline; links with codes; shapes with codes and area.",
                                 {"corridor": "", "station": "", "baseline?": "name or alignment, default: the first", "codes?": "codes to keep"}),
        "list_assemblies": ("Assemblies with their subassemblies (for corridor_create); with parameters: true each subassembly's "
                            "parameters (key, name, type, value) for assembly_edit.",
                            {"assembly?": "only this one", "parameters?": "default false"}),
        "get_corridor_parameters": ("Subassembly parameters as applied at a corridor station (nearest frequency station): value, "
                                    "design value, overridden. For corridor_overrides_set.",
                                    {"corridor": "", "station": "", "baseline?": "default: first", "subassembly?": "only this one",
                                     "overridden_only?": "default false"}),
        "get_corridor_feature_lines": ("Corridor feature lines by code over a station range: side, start/end station, plan and 3D "
                                       "length, offset and elevation range, points [station, offset, elevation, x, y]; plus the point, "
                                       "link and shape codes the sections in that range carry.",
                                       {"corridor": "", "baseline?": "name or alignment, default: the first", "codes?": "default: all",
                                        "from_station?": "", "to_station?": "", "points?": "default true",
                                        "max_points?": "per feature line, default 500 (thinned beyond)", "offset_baselines?": "default false",
                                        "limit?": "feature lines, default 200"}),
        "get_corridor_targets": ("Subassembly targets of each region (surface, width/offset, elevation/slope) with the objects they "
                                 "point at, and the corridor's slope patterns.",
                                 {"corridor": "", "baseline?": "", "region?": ""}),
        "get_corridor_transitions": ("Transition sets of each baseline: subassembly, parameters with start/end station and value, "
                                     "transition type.", {"corridor": "", "baseline?": ""}),
        "get_corridor_regions": ("Regions of each baseline with their extra stations, overridden stations (geometry / parameters) "
                                 "and station count; whether the baseline follows a feature line.", {"corridor": "", "baseline?": ""}),
        "get_corridor_codes": ("Point, link and shape codes a corridor uses, and its feature-line codes with their pay items.", {"corridor": ""}),
        "get_pay_items": ("Pay item ids attached to objects (QTO), and the pay item file in use.", {"handles": "list"}),
    },
    "Gravity networks": {
        "list_pipe_networks": ("Gravity pipe networks: parts list, reference surface/alignment, pipe and structure counts.", {}),
        "list_pipes": ("Gravity pipes: part, inner diameter, slope (m/m), length, start/end, connected structures.", LIMIT_200),
        "list_structures": ("Gravity structures: part, location, rim/sump elevation, connected pipes.", LIMIT_200),
        "alignment_stations": ("Stations of an alignment: geometry points (default), PIs, station equations, or every 'interval'; "
                               "each with the station label (equations applied) and [x, y].",
                               {"alignment": "", "kind?": "geometry (default) | pi | equation | interval | all", "interval?": "m",
                                "limit?": "default 1000"}),
        "alignment_cross_slope": ("Superelevation cross slopes of an alignment at stations, per lane / shoulder segment, as Civil 3D "
                                  "computes them from the alignment's superelevation data.",
                                  {"alignment": "", "stations": "[station, ...]",
                                   "segments?": "[left_outside_shoulder | left_outside_lane | left_inside_lane | left_inside_shoulder | "
                                                "right_inside_shoulder | right_inside_lane | right_outside_lane | right_outside_shoulder] (default all)",
                                   "smoothing?": "default true"}),
        "profile_view_point": ("Profile view coordinates both ways: drawing points -> station and elevation, and station / "
                               "elevation pairs -> drawing points. inside: false outside the view's graph.",
                               {"profile_view": "", "points?": "[[x, y], ...]", "stations?": "[[station, elevation], ...]"}),
        "alignment_distance": ("Perpendicular distance from stations of one alignment to another, with the station on the other.",
                               {"alignment": "", "other": "", "stations": "[station, ...]"}),
        "list_view_frames": ("Plan Production already in the drawing: view frame groups with each view frame (alignment, station "
                             "range, sheet) and match lines (number, station). Creating them is a Civil 3D command, not in the API.", {}),
        "list_civil_tables": ("Civil 3D's own tables already in the drawing: point, parcel, parcel segment, alignment and legend "
                              "tables (handle, layer, extents).", {}),
        "list_unused": ("AutoCAD records that purge would remove now (blocks, layers, linetypes, text / dimension / multileader / "
                        "table styles, regapps), without removing anything. One pass: records freed only by purging others are "
                        "not listed. Civil 3D styles are not covered (no usage check in the API).",
                        {"kinds?": "[blocks | layers | linetypes | text_styles | dim_styles | mleader_styles | table_styles | regapps] (default all)"}),
        "list_groups": ("AutoCAD groups: name, description, selectable, member count and handles.", {}),
        "tin_triangles": ("Triangles of a TIN surface whose centroid lies in a window: three [x,y,z] each.",
                          {"surface": "", "window": "[[xmin,ymin],[xmax,ymax]]", "limit?": "default 500"}),
        "tin_vertices": ("TIN vertices of a surface inside a polygon.",
                         {"surface": "", "polygon": "[[x,y], ...]", "limit?": "default 1000"}),
        "get_source_tags": ("Objects that carry an import tag (source model, element ID, run), from source_tag_set or an import: "
                            "for given handles, or every tagged object of model space filtered by source / source_id.",
                            {"handles?": "[handle, ...]", "source?": "text contained in the source", "source_id?": "exact element ID",
                             "limit?": "default 500"}),
        "network_cover_check": ("Gravity pipes whose cover to their reference surface is below min_cover or above max_cover, as Civil "
                                "3D measures it, with the points and amounts.",
                                {"network": "", "min_cover?": "drawing units", "max_cover?": "drawing units", "pipes?": "[name or handle, ...] default all",
                                 "limit?": "default 500"}),
        "network_trace": ("The chain of pipes and structures between two parts of a gravity network (shortest path), with "
                          "each pipe's length, slope and flow direction and each structure's rim and sump. connected: false "
                          "when no path exists.",
                          {"from": "structure or pipe: name or handle", "to": "structure or pipe: name or handle",
                           "network?": "limits name look-up to this network"}),
        "list_gravity_parts": ("Without parts_list: the gravity parts lists. With it: its pipe and structure families and sizes "
                               "(use these to fill 'family' + 'inner_diameter' / 'size_index' in pipe_network_add).",
                               {"parts_list?": "name or handle"}),
        "network_hgl": ("Hydraulic and energy grade lines and flow of a gravity network's pipes and structures, next to each pipe's "
                        "crown at both ends (by flow direction) and each structure's rim, with the differences "
                        "(hglAboveCrownUp/Down, hglBelowRim). Facts only; judge them against your design criteria.",
                        {"network": ""}),
"get_part_data": ("Every catalogue field of the parts of a gravity or pressure network (wall thickness, material, inner / "
                          "outer sizes, custom fields), with units.",
                          {"network": "gravity or pressure network", "kind?": "all (default) | pipes | structures | fittings | appurtenances",
                           "parts?": "part names", "fields?": "field names to keep", "limit?": "default 200"}),
        "pipe_ground_profile": ("Ground along every pipe of a network: at both ends and every 'interval', the surface elevation, the "
                                "pipe invert, centre and outside top, and the cover to the outside top; min / max cover per pipe.",
                                {"network": "gravity or pressure network", "surface": "TIN surface", "interval?": "m, default 5",
                                 "pipes?": "pipe names", "limit?": "pipes, default 200"}),
                "network_interference": ("Distances between the pipes of two networks (gravity or pressure), or within one network: every "
                                 "pair closer than 'within' outside to outside, with the gap (negative = overlap), the location, "
                                 "which pipe is above and the vertical separation. Only straight circular pipes are measured; "
                                 "see complete and excludedPipes. Compare the gaps with the clearance your criteria require.",
                                 {"network1": "", "network2?": "default: network1 against itself",
                                  "within?": "search distance in m, default 1.0 (a filter, not a limit)", "limit?": "default 500"}),
    },
    "Pressure networks": {
        "list_pressure_networks": ("Pressure networks: parts list, reference surface/alignment, part and pipe-run counts, elevations.", {}),
        "list_pressure_pipes": ("Pressure pipes: part, part and object descriptions, diameters and wall (metres), lengths, slope, "
                                "elevations, cover, start/end, handle.", LIMIT_200),
        "list_pressure_fittings": ("Pressure fittings: part, type, connections, deflection angle, location, handle.", LIMIT_200),
        "list_pressure_appurtenances": ("Valves, hydrants and other appurtenances: part, type, connections, location, handle.", LIMIT_200),
        "list_pipe_runs": ("Pipe runs of pressure networks with their alignment, profile and part count.", {"network_name?": "only this network"}),
        "list_pressure_part_sizes": ("Without parts_list: the pressure parts lists (name, handle, pipe size count). "
                                     "With it: the part descriptions for part_type, to choose 'size' and 'match' values.",
                                     {"parts_list?": "name or handle", "part_type?": "Pipe (default), Fitting, Appurtenance, Elbow, Tee, Reducer, Valve, ...",
                                      "contains?": "text filter, e.g. '150'", "catalog?": "true: list what the list's catalogue offers (add them to the list in Civil 3D's parts list dialog)",
                                      "limit?": "default 100"}),
    },
    "Styles and meta": {
        "list_styles": ("Style names of one kind (for the 'style' / 'label_set' parameters of edit operations). Without a style name an "
                        "edit uses 'Standard' when the drawing has it, otherwise the first style listed.", {"kind": STYLE_KINDS}),
        "get_style": ("What one style contains: a label style's text components and their contents (the property-field syntax to "
                      "copy into label_style_create) and its dragged state and leader, a band style's title and height, a profile "
                      "view band set's bands. Object and "
                      "view styles also list 'settable' (every value style_set accepts, as path: current value) and 'display' (the "
                      "display / hatch / marker components per view that style_display_set accepts).",
                      {"kind": "a list_styles kind", "name": "", "properties?": "list settable paths (default: yes; label styles: no)",
                       "display?": "list display components (default true)", "filter?": "only paths / components containing this text"}),
        "get_label_group": ("The labels inside a label group (station, geometry point, profile, contour label groups): index, "
                            "location, visibility, pinned, rotation, which changes its style allows, text components.",
                            {"handle": "label group handle", "limit?": "default 200"}),
        "describe_api": ("Developer aid: public members of an Autodesk.* .NET type loaded in Civil 3D.",
                         {"type_name": "full type name", "contains?": "member name filter", "limit?": "default 300"}),
        "diagnose_save": ("Why the drawing cannot be saved ('object cannot be saved ... no file was created'). Read only. Checks "
                          "the header's current layer / styles, writes every object through a probe copy filer (objects that fail "
                          "to write; objects that still point at erased ones), and writes a real copy to %TEMP% that is deleted "
                          "again (the end-to-end save check).",
                          {"scan?": "default true", "save_copy?": "default true",
                           "soft_refs?": "also list soft pointers to erased objects (default false)", "limit?": "rows per list, default 100",
                           "max_objects?": "default 2000000"}),
        "get_edit_permission": ("Whether editing is currently allowed in the active drawing, and how to allow it; plus 'files': "
                                "the folders this PC allows MCP clients to read and write (policy.json), when it restricts them.", {}),
        "get_edit_status": ("Find an edit by request UUID. Check this after a timeout before retrying. Status remains available while Civil 3D is busy.",
                            {"target": "original drawing target", "request_id": "original edit UUID"}),
        "list_actions": ("What the installed plugin supports (names only). Use 'help' for descriptions.", {}),
    },
}

SEWERGEMS_INPUT = {
    "path?": "full path of the SewerGEMS workbook (.xlsx with sheets Manhole, Outfall, Conduit)",
    "manholes_csv?": "or: manhole FlexTable CSV (must include X and Y)", "outfalls_csv?": "", "conduits_csv?": "conduit FlexTable CSV",
    "rename_csv?": "two columns: SewerGEMS label, drawing label (e.g. MH-19,MH-1-19)",
    "line_prefix?": "default 'LINE' (lines are LINE1, LINE1-3, ...)",
}

WATERGEMS_INPUT = {
    "path": "full path of the WaterGEMS full-output workbook (.xlsx with sheets Pipe, Junction, PRV, ...)",
    "target?": "from get_drawing_info (default: the active drawing)",
    "parts_list?": "pressure parts list, default 'Water'; its pipes, tees, bends and gate valves are used",
    "cover?": "m to the top of pipe below the WaterGEMS node elevation (taken as ground), default 1.0",
    "sizes?": "override the drawn size per WaterGEMS bore, e.g. {\"99.4\": 110}; default: PVC/PE bore -> next outside diameter, others -> DN",
    "valve_layer?": "CAD layer of valve chambers (closed polylines or blocks) -> gate valves on the model pipe beneath",
    "service_layers?": "CAD layers of service connections (polylines; size read from the layer name, e.g. WATER-63) -> teed-off pipes",
    "hydrant_layer?": "CAD layer of hydrant blocks (reported; kept as blocks)", "cad_pipe_layers?": "CAD layers of the drawn pipes -> difference report",
    "main_min_mm?": "pipes of at least this drawn size get profile views, default 160", "line_prefix?": "default 'WL'",
    "min_line_length?": "m, default 50", "valve_tolerance?": "m, default 3", "tap_tolerance?": "m, default 1.5",
    "part_end_clearance?": "m kept between a valve or tap and a pipe end or another valve/tap, default 2",
    "stand_in_od_factor?": "outside diameter / DN assumed for a stand-in part when setting cover, default 1.15",
    "elbow_min_deflection?": "degrees below which two pipes meet without a bend, default 5",
    "elbow_tolerance?": "degrees a deflection may differ from a catalogue bend, default 6",
}

PP_SHEETS_INPUT = {
    "template": "full path of an office sheet drawing to copy (its layout has plan, profile and key-plan viewports, title block, list of lines, sheet label)",
    "template_layout?": "layout in the template (default: its first)",
    "mode?": "auto (default) | views (Civil 3D profile views in the drawing) | rows (plain-CAD profiles stacked in rows)",
    "sheets?": "rows mode: [{lines: [names], plan_window?: [xmin, ymin, xmax, ymax]}, ...] one entry per sheet",
    "row_spacing?": "rows mode: m between the profile rows of two sheets, default 500",
    "first_row_center?": "rows mode: [x, y] profile centre of the first sheet (default: the template's)",
    "max_length?": "views mode: maximum span per sheet, default 500 drawing units, capped at the profile viewport width",
    "profile_views?": "views mode: only these profile views",
    "plan?": "fit (default: zoom to the sheet's alignments at a standard scale) | template (keep the template's plan area)",
    "plan_scales?": "allowed plan scales N of 1:N, default 100 ... 10000", "plan_margin?": "default 0.1 (10 %)",
    "first_sheet?": "number of the first sheet, default 1", "total_sheets?": "for the label ( n / total ), default: the last sheet",
    "layout_prefix?": "default '' (layouts 01, 02, ...)", "line_layer?": "layer of the list of lines, default 'EN-LINE NAME'",
    "label_contains?": "text of the sheet label, default 'PLAN/PROFILE'",
    "viewports?": "{plan, profile, key}: template viewport handles (from inspect_file) when the automatic choice is wrong",
}

# computed in the MCP server from read actions; they never reach the plugin under these names
LOCAL_ACTIONS: Group = {
    "help": ("This catalogue with every parameter. Pass topic to narrow it.",
             {"topic?": "an action or edit operation name (full summary and every parameter), a [group title] as in the tool "
                        "description (what each of its entries does), or several of either separated by commas"}),
    "read_batch": ("Several reads in one call (up to 20), run in order; each answer or error comes back in the same order. Use it "
                   "to gather what a task needs at once, e.g. get_drawing_info + list_alignments + list_profiles + list_surfaces. "
                   "view_snapshot, edits and imports are not allowed inside.",
                   {"reads": "[{action, params?}, ...]", "target?": "drawing target from get_drawing_info, passed to every read that has none",
                    "stop_on_error?": "default false: later reads still run"}),
    "check_layer_names": ("QA: layers whose names do not fully match a regular expression (e.g. the BEP layer convention).",
                          {"pattern": "regular expression", "skip_xref_layers?": "default true", "target?": "from get_drawing_info"}),
    "check_default_names": ("QA: surfaces, alignments and networks still carrying Civil 3D's auto-generated names.",
                            {"target?": "drawing target from get_drawing_info; defaults to the drawing read first"}),
    "sewergems_check": ("Read a Bentley SewerGEMS export and check it without drawing: manholes, conduits, drops, problems "
                        "(missing nodes, uphill pipes, crown above ground, ...) and the profile lines it would make.", SEWERGEMS_INPUT),
    "sewergems_import": ("Build a SewerGEMS export in the open drawing: a gravity network (manholes named as in SewerGEMS or the "
                         "rename table, pipes at the SewerGEMS inverts), then per line an alignment from the downstream end, a ground "
                         "profile through the manhole rims and a profile view with that line's parts. Needs edit permission; stops "
                         "without drawing if sewergems_check reports problems.",
                          {**SEWERGEMS_INPUT, "target": "from get_drawing_info", "request_id": "one UUID for the import", "network?": "default 'Sewer'", "parts_list?": "default 'Sanitary Sewer'",
                          "pipe_family?": "words of the pipe family, default 'PVC'",
                          "structure_family?": "default 'Cylindrical Junction Structure NF SI' (flat top, fits 1.2 m deep manholes); added to the parts list if missing",
                          "structure_diameter?": "mm, default 1200", "profile_views_at?": "[x,y] top-left of the first view, default 50 below the network",
                          "profile_view_gap?": "vertical gap between views, default 30",
                          "presentation?": "false to skip styling; or overrides of: pipe_style, structure_style, structure_label_style, "
                           "pipe_label_style, pipe_label_text, label_height_mm, alignment_label_set, profile_view_style, band_table",
                           "profile_view_style?": "overrides the presentation setting", "band_set?": "band set for the profile views: a name, or auto (Standard when it has bands, else an Elevations band set)", "dry_run?": "validate the core network, profiles, and styles transaction",
                           "finish_attempt?": "default 1. Increment only after the preceding finishing transaction is confirmed rolled back."}),
    "qa_checks": ("QA facts on the drawing: objects on layer 0 (model space), records purge would remove, structures with no "
                  "pipes, gravity pipes with a free end, out-of-date surfaces and corridors. Counts and handles only.",
                  {"checks?": "[layer_0 | unused | lonely_structures | open_pipe_ends | out_of_date] (default all; [] runs no checks)",
                   "target?": "from get_drawing_info"}),
    "model_compare": ("Compare a SewerGEMS or WaterGEMS export with the network in the drawing, by the import tags (element ID) "
                      "and, for untagged parts, by name: levels, sizes, lengths, positions, connectivity / flow direction, "
                      "material, parts only in the model or only in the drawing. Requires a drawing set to metres. "
                      "Facts only, beyond the tolerances.",
                      {"model": "sewergems | watergems", "path?": "the export workbook (WaterGEMS: required)",
                       "manholes_csv?": "SewerGEMS CSV exports instead of path", "outfalls_csv?": "", "conduits_csv?": "",
                       "rename_csv?": "SewerGEMS rename table used by the import", "sizes?": "WaterGEMS size overrides used by the import",
                       "cover?": "WaterGEMS cover used by the import, default 1.0",
                       "network?": "default 'Sewer' / 'Water'", "source?": "exact source tag text (case-insensitive), default "
                       "'SewerGEMS: <file name>' / 'WaterGEMS: <file name>'",
                       "tolerances?": "{level: 0.005 m, length: 0.05 m, position: 0.05 m, diameter_pct: 5, fitting: 0.3 m (WaterGEMS: "
                       "how far a pipe end may stop short of its node at a fitting or valve, per end)}",
                       "target?": "from get_drawing_info"}),
    "band_table_refresh": ("Redraw one SewerGEMS line's band table (the drawn table under its profile view) from the drawing as it "
                           "is now: rims, inverts, depths, chainage, slopes and sizes of the pipes along the line's alignment. The old "
                           "table is found by its tag (imports since 0.25) or, for older imports, by the band layers inside its frame, "
                           "and is replaced in one transaction. Requires a metric drawing and edit permission.",
                           {"line": "line name, e.g. LINE1", "target": "from get_drawing_info", "request_id": "new edit request UUID",
                            "network?": "default 'Sewer'", "alignment?": "default: the line name",
                            "profile_view?": "default '<line> - Profile'", "material?": "text for the PIPE MATERIAL row "
                            "(default: each pipe's part family)", "erase_untagged?": "true to erase untagged text and grid candidates in the frame; "
                            "false keeps them. Omit for tagged tables. Dry run previews the candidate count.", "dry_run?": ""}),
    "pp_sheets_plan": ("Plan and profile sheets from an office sheet template, without drawing: which profiles, lines, plan scale and "
                       "label each sheet gets, and what was found in the template (viewports, list of lines, label, key-plan box, scale bar).",
                       PP_SHEETS_INPUT),
    "pp_sheets_create": ("Make plan and profile sheets as layouts of the open drawing from an office sheet template: per sheet the "
                         "profile viewport on its profiles, the plan viewport zoomed to its lines, the key-plan box and scale bar "
                         "adjusted, the list of lines and the sheet label rewritten. Run pp_sheets_plan first.",
                         {**PP_SHEETS_INPUT, "target": "from get_drawing_info", "request_id": "new edit request UUID",
                          "if_exists?": "error (default) | replace existing layouts of the same names"}),
    "watergems_check": ("Read a Bentley WaterGEMS export (and the drawing's CAD layers, when given) without drawing: pipes by "
                        "material and size, the catalogue parts that will stand in, CAD valves/services/hydrants matched to the "
                        "model, the profile lines of the mains, and where model and drawing differ.", WATERGEMS_INPUT),
    "watergems_import": ("Build a WaterGEMS export in the open drawing as a pressure network: pipes at 'cover' below ground, "
                         "PRVs, tees and bends at the nodes, gate valves and service taps from CAD layers, plan labels with the real "
                         "material and size, then an alignment, ground profile and profile view per main. Needs edit permission.",
                         {**{key: value for key, value in WATERGEMS_INPUT.items() if key != "target?"},
                          "target": "from get_drawing_info", "request_id": "one UUID for the import",
                          "network?": "default 'Water'", "profile_views_at?": "[x,y], default 50 below the network",
                          "profile_view_gap?": "default 30", "profile_view_style?": "default 'Profile View'", "band_set?": "default auto: Standard when it has bands, else an Elevations band set (e.g. EG-FG Elevations and Stations), or a name",
                          "dry_run?": "validate the network transaction only"}),
}

IMPORT_ACTIONS = {"sewergems_import", "watergems_import", "pp_sheets_create", "band_table_refresh"}

# --------------------------------------------------------------------------- edit operations (inside action 'edit')

EDIT_ACTION = (
    "Run a batch of operations on a specific open drawing. First call get_drawing_info and verify the drawing name. "
    "Pass its target and new_edit_request_id as target and request_id. Use the target from the reads used to prepare this edit. "
    "A changed session or active drawing stops the edit. The drawing operations share one transaction. "
    "dry_run aborts that transaction after validation and is not recorded under its request_id, so the same ID can be used "
    "for the real edit. File outputs run after commit. Editing requires permission for the "
    "target drawing. If the response is interrupted, check get_edit_status with the original target and request_id; "
    "if retryable is true, resend with the same parameters and request ID. If state is 'error' and retryable is false "
    "or absent, inspect the drawing and receipt before attempting another edit."
)

LAYER_PROPS = {"color?": ACI, "on?": "", "frozen?": "", "locked?": "", "plot?": ""}
ON_LAYER = {"layer?": "default: current layer", "color?": ACI}
DRAW_ON = {**ON_LAYER, "layout?": "paper-space layout to draw on (default: model space)",
           "in_block?": "draw inside this block definition instead (block coordinates; every reference updates)"}
IF_EXISTS = {"if_exists?": "error (default) | skip | replace"}
NETWORK_PROPS = {"reference_surface?": "", "reference_alignment?": "", "description?": ""}
PROFILE_STYLE = {"layer?": "", "style?": "", "label_set?": ""}
PVIS = ("[[station, elevation], ...] or [{station, elevation, curve?: parabola|circular|asymmetric|none, length?, k?, "
        "radius?, lengths?: [before, after]}]; curve inferred from length/k/radius/lengths")

EDIT_GROUPS: dict[str, Group] = {
    "Layers and existing objects": {
        "layer_create": ("Create a layer.", {"name": "", **LAYER_PROPS, "if_exists?": "'skip' to accept an existing layer"}),
        "layer_set": ("Change a layer, or several with names (wildcards * ?; xref layers are left out).",
                      {"name?": "the layer to change (an existing layer)", "names?": "[name or pattern, ...] instead of name", "new_name?": "one layer only", **LAYER_PROPS}),
        "entity_set": ("Set the layer, colour, linetype, lineweight, linetype scale, transparency or plot style of objects.",
                       {"handles": "list", "layer?": "", "color?": ACI + ", bylayer or byblock",
                        "linetype?": "e.g. DASHED, CENTER (loaded from acadiso.lin if needed), bylayer, byblock",
                        "lineweight?": "mm, e.g. 0.35, or bylayer | byblock | default", "linetype_scale?": "",
                        "transparency?": "percent 0-90, or bylayer | byblock", "plot_style?": "named plot style (STB drawings only)"}),
        "entity_move": ("Displace objects.", {"handles": "list", "dx?": "", "dy?": "", "dz?": ""}),
        "entity_copy": ("Copy plain AutoCAD entities with a displacement; returns the new handles.", {"handles": "list", "dx?": "", "dy?": "", "dz?": ""}),
        "entity_rotate": ("Rotate plain AutoCAD entities about a base point (counter-clockwise).", {"handles": "list", "base": XY, "angle_deg": ""}),
        "entity_scale": ("Scale plain AutoCAD entities about a base point.", {"handles": "list", "base": XY, "factor": ""}),
        "entity_erase": ("Erase objects by handle (any object type, including Civil 3D objects and network parts).", {"handles": "list"}),
        "text_set": ("Change existing TEXT, MTEXT or block attributes: content, height, rotation, position, justification, text style, "
                     "width factor and oblique angle (TEXT), wrap width, line spacing and background mask (MTEXT).",
                     {"handle?": "one object", "handles?": "or several", "text?": "", "height?": "", "rotation_deg?": "absolute angle",
                      "at?": "[x,y] new insertion / justification point", "style?": "text style",
                      "justify?": "TEXT: BaseLeft, BaseCenter, MiddleCenter, TopRight, ...; MTEXT: TopLeft ... BottomRight",
                      "width_factor?": "TEXT", "oblique_deg?": "TEXT, -85 to 85", "width?": "MTEXT wrap width, 0 = none",
                      "line_spacing?": "MTEXT factor 0.25-4", "background_mask?": "MTEXT true/false",
                      "mask_scale?": "MTEXT border offset factor 1-5", "mask_color?": "ACI, or 'background'"}),
        "label_set": ("Change existing Civil 3D labels (pipe, structure, station-offset, surface, note, ... labels): rotation, "
                      "location, flip, reverse, pin, leader, style, layer, per-component text overrides, reset. Labels placed as a "
                      "group along an alignment or profile are changed through their label set / style instead.",
                      {"handle?": "one label", "handles?": "or several", "rotation_deg?": "(styles that fix the orientation ignore it)",
                       "location?": "[x,y] label position (not with pinned: true; a pinned label needs pinned: false to move)", "flipped?": "",
                       "reversed?": "", "pinned?": "true: back on its anchor, fixed there", "leader_visible?": "",
                       "style?": "a style of the label's type (list_styles)", "layer?": "",
                       "texts?": "[{component, text ('' removes the override), justify?: Left|Center|Right}] component names from get_style",
                       "clear_overrides?": "true", "reset?": "all | location | properties (done first)"}),
        "label_group_member_set": ("Change single labels inside a label group (e.g. one station label of an alignment): "
                                   "visible, location, rotation, flip, reverse, pin, text overrides, reset. Indexes from get_label_group.",
                                   {"handle": "label group handle", "indexes?": "[index]", "near?": "[x,y] the label nearest this point",
                                    "all?": "every label of the group", "visible?": "", "location?": "[x,y] one label only",
                                    "rotation_deg?": "", "flipped?": "", "reversed?": "", "pinned?": "",
                                    "texts?": "[{component, text ('' removes the override)}]", "reset?": "all | location | properties"}),
        "object_set": ("Rename / describe / restyle / re-layer a Civil 3D object, or describe / restyle / re-layer several of one kind (names).",
                       {"kind": "alignment | profile | surface | corridor | assembly | pipe_network | pressure_network", "name?": "",
                        "names?": "[name, ...] instead of name (no new_name)",
                        "alignment?": "required when kind is profile", "new_name?": "", "description?": "", "style?": "", "layer?": ""}),
    },
    "Drawing (AutoCAD)": {
        "draw_line": ("Draw a line.", {"start": XYZ, "end": XYZ, **DRAW_ON}),
        "draw_polyline": ("Draw a polyline (2D if all z are equal, otherwise 3D).", {"points": "[[x,y] or [x,y,z], ...]", "closed?": "", **DRAW_ON}),
        "draw_point": ("Draw an AutoCAD point.", {"at": XYZ, **DRAW_ON}),
        "draw_circle": ("Draw a circle.", {"center": XYZ, "radius": "", **DRAW_ON}),
        "draw_arc": ("Draw an arc, counter-clockwise from start_deg to end_deg (0 = east).",
                     {"center": XYZ, "radius": "", "start_deg": "", "end_deg": "", **DRAW_ON}),
        "draw_text": ("Draw single-line text.", {"text": "", "at": XYZ, "height?": "default 2.5", "rotation_deg?": "", "style?": "text style", **DRAW_ON}),
        "draw_mtext": ("Draw multiline text (\\P starts a new line).",
                       {"text": "", "at": XYZ, "height?": "default 2.5", "width?": "wrap width", "rotation_deg?": "", "style?": "text style", **DRAW_ON}),
        "draw_annotations": ("Draw up to 5,000 line and text items inside one edit operation.",
                             {"items": "[{op: draw_line | draw_text | draw_mtext, ...}, ...]"}),
        "draw_hatch": ("Hatch a closed boundary given by its corner points.",
                       {"points": "[[x,y], ...]", "pattern?": "SOLID (default), ANSI31, AR-CONC, ...", "scale?": "",
                        "keep_boundary?": "default true (associative hatch)", **DRAW_ON}),
        "draw_dimension": ("Draw a dimension. Linear types take from / to / line_at; radial and diametric a circle or arc "
                           "(handle) or points; angular a vertex and two points (or two lines); arc_length an arc (handle) or "
                           "centre + ends; ordinate a feature point and a leader end.",
                           {"type?": "aligned (default) | horizontal | vertical | rotated | radial | diametric | angular | angular_lines | arc_length | ordinate",
                            "from?": XY, "to?": XY, "line_at?": "[x,y] a point on the dimension line (linear)",
                            "angle_deg?": "rotated: dimension line angle; radial/diametric: where on the circle (default 45)",
                            "handle?": "circle or arc (radial, diametric, arc_length)", "center?": XY, "chord_point?": "[x,y] on the circle",
                            "far_chord_point?": "diametric without handle", "leader_length?": "",
                            "arc_at?": "[x,y] where the dimension arc passes (angular, arc_length)",
                            "line1?": "[[x,y],[x,y]] angular_lines", "line2?": "[[x,y],[x,y]]",
                            "at?": "[x,y] ordinate feature point", "leader_end?": "[x,y] ordinate text end", "axis?": "ordinate: x (default) | y",
                            "text?": "override text", "style?": "dimension style", **DRAW_ON}),
        "draw_leader": ("Draw a multileader: an arrow with a text note.",
                        {"arrow_at": XY, "text_at": XY, "text": "", "height?": "default: the multileader style", "style?": "multileader style", **DRAW_ON}),
        "draw_table": ("Draw a table from rows of cell values, or from a CSV file (csv).",
                       {"at": "[x,y] top-left corner", "rows?": "[[cell, ...], ...]; or csv",
                        "csv?": "full path of a .csv / .txt to read the rows from (up to 2000 rows)", "delimiter?": ", ; | or tab (default: guessed from the first line)", "title?": "merged title row", "text_height?": "default 2.5",
                        "row_height?": "", "column_width?": "", **DRAW_ON}),
        "draw_xline": ("Draw a construction line (infinite both ways) or a ray (one way).",
                       {"through": XY, "to?": "[x,y] second point", "angle_deg?": "instead of to", "ray?": "default false", **DRAW_ON}),
        "draw_mline": ("Draw a multiline (parallel lines of a multiline style, e.g. both kerbs of a road).",
                       {"points": "[[x,y], ...]", "style?": "multiline style, default the current (STANDARD: two lines 1 unit apart)",
                        "scale?": "multiplies the style's offsets", "justification?": "top | zero (default) | bottom", "closed?": "", **DRAW_ON}),
        "draw_solid": ("Draw a 2D filled solid (SOLID) from 3 or 4 corners given in order around the shape.",
                       {"points": "[[x,y], ...] 3 or 4", **DRAW_ON}),
    },
    "Editing geometry (AutoCAD)": {
        "entity_offset": ("Offset curves (lines, arcs, circles, polylines, splines, ellipses) by a distance, to a side or both.",
                          {"handles": "list", "distance": "", "side?": "[x,y] a point on the side to offset to",
                           "direction?": "positive | negative | both (instead of side)", "count?": "repeat outward, default 1", "layer?": "default: the source's"}),
        "entity_explode": ("Explode objects (polylines, blocks, dimensions, hatches, regions, ...) into their parts.",
                           {"handles": "list", "keep_original?": "default false"}),
        "entity_join": ("Join curves to a target curve end to end (lines to lines, arcs to arcs; mixed lines / arcs / polylines become one polyline).",
                        {"handle": "target curve", "handles": "curves to join to it"}),
        "entity_mirror": ("Mirror objects about a line; text stays readable unless mirror_text is true.",
                          {"handles": "list", "from": XY, "to": XY, "keep_original?": "default true (mirrored copies)", "mirror_text?": "default false"}),
        "curve_break": ("Break a curve at points (it becomes several curves), or cut the piece between two points out.",
                        {"handle": "", "at?": "[[x,y], ...] break points", "between?": "[[x,y],[x,y]] remove the part between",
                         "tolerance?": "max distance of a point from the curve, default 0.01"}),
        "curve_extend": ("Extend a line, arc or open polyline to a point on its extension, or to a boundary object.",
                         {"handle": "", "to?": XY, "boundary?": "handle of the object to extend to", "end?": "auto (default) | start | end"}),
        "polyline_edit": ("Edit a polyline's vertices: insert, remove, move, set bulge (arc) or widths; open or close it; set its elevation.",
                          {"handle": "LWPOLYLINE", "edits?": "[{action: insert {index, at, bulge?} | remove {index} | move {index, to} | "
                                     "bulge {index, bulge or arc_deg} | width {index?, width or start_width/end_width}}] in order, 0-based indexes",
                           "closed?": "", "elevation?": ""}),
        "entity_array": ("Copy objects in a rectangular grid, around a centre, or along a path curve.",
                         {"handles": "list", "kind": "rectangular | polar | path",
                          "rows?": "rectangular", "columns?": "", "row_spacing?": "", "column_spacing?": "", "angle_deg?": "rectangular: grid angle; polar: total angle (default 360)",
                          "center?": "polar", "count?": "polar / path, original included", "rotate_items?": "polar, default true",
                          "path?": "handle of the path curve", "spacing?": "path, instead of count", "align_items?": "path, default false"}),
        "draw_order": ("Bring objects to the front or back, or above / below a reference object (hatches, wipeouts, images, text).",
                       {"handles": "list", "to": "front | back | above | below", "reference?": "handle, for above / below"}),
        "hatch_set": ("Change existing hatches: pattern, scale, angle, background colour, or make them non-associative.",
                      {"handles": "list", "pattern?": "e.g. ANSI31, AR-CONC, SOLID", "scale?": "", "angle_deg?": "",
                       "background_color?": "ACI, or 'none'", "associative?": "false to detach from the boundary"}),
        "table_set": ("Change an existing AutoCAD table: cell text, height and alignment; insert or delete rows and columns; widths and heights.",
                      {"handle": "", "cells?": "[{row, column, text?, height?, alignment?: TopLeft ... BottomRight}] 0-based",
                       "insert_rows?": "[{at, count?, height?}]", "delete_rows?": "[{at, count?}]",
                       "insert_columns?": "[{at, count?, width?}]", "delete_columns?": "[{at, count?}]",
                       "column_widths?": "[w0, w1, ...]", "row_height?": "every row", "text_height?": "every cell"}),
    },
    "Blocks": {
        "draw_block": ("Insert a block that is already defined in the drawing (see list_blocks).",
                       {"name": "", "at": XYZ, "scale?": "default 1", "rotation_deg?": "", "attributes?": "{TAG: value, ...}", **DRAW_ON}),
        "block_define": ("Define a block from existing plain AutoCAD entities, or redefine an existing block with them "
                         "(if_exists replace: every reference shows the new content, attributes synced).",
                         {"name": "", "handles": "list", "base": "[x,y] insertion base point",
                          "replace_originals?": "erase them and insert the block in their place",
                          "if_exists?": "error (default) | replace"}),
        "attribute_set": ("Change attribute values of block references, and / or the look of their attributes (those references only): "
                          "one (handle), several (handles) or every reference of a block in model space and on layouts (block). With "
                          "several, a reference without a tag is skipped and listed.",
                          {"handle?": "", "handles?": "[handle, ...]", "block?": "block name: all its references", "attributes?": "{TAG: value, ...}",
                           "properties?": "{TAG: {at?: [x,y], height?, rotation_deg?, width_factor?, invisible?, layer?, color?}, ...}"}),
        "block_edit": ("Edit an existing block definition: rename, base point, description, units, explodable, uniform scale, and "
                       "its attribute definitions (add, edit, rename, remove); every reference is then synced like ATTSYNC "
                       "(values kept, new attributes get their default). The block's geometry: list_entities block=<name> "
                       "gives handles for the entity_* operations, and draw_* operations take in_block. Dynamic blocks' "
                       "copies are updated too.",
                       {"name": "block name", "rename?": "new name", "base?": "[x,y,z] new base point (block coordinates; references keep their insertion point)",
                        "description?": "", "units?": "Millimeters | Meters | Undefined | ... (insert units)", "explodable?": "", "uniform_scale?": "",
                        "add_attributes?": "[{tag, at: [x,y], prompt?, default?, height?, rotation_deg?, width_factor?, style?, layer?, color?, "
                                           "justify?: left|center|right|middle|top_left|..., invisible?, constant?, preset?, verify?, lock_position?}]",
                        "edit_attributes?": "{TAG: {same keys as add_attributes; tag renames it}}", "remove_attributes?": "list of tags",
                        "sync?": "update the attributes of existing references (default true)"}),
        "block_replace": ("Replace block references with another block, keeping insertion point, scale, rotation, layer and the "
                          "values of attributes the two blocks share.",
                          {"to": "block to use", "handles?": "references to replace", "from?": "or: every reference of this block",
                           "keep_values?": "copy attribute values by tag (default true)"}),
        "block_delete": ("Delete block definitions. A block with references is refused unless erase_references is true; one "
                         "nested in another block is refused.",
                         {"names": "block names", "erase_references?": "erase its references too (default false)"}),
        "block_import": ("Bring block definitions in from another drawing (.dwg/.dwt/.dxf), or the whole file as one block.",
                         {"path": "full path", "blocks?": "block names to copy; omit to bring the whole file in as one block",
                          "as_block?": "name for the whole-file block (default: the file name)", "replace?": "redefine blocks the drawing already has (default false); the drawing's own layers and styles are never changed"}),
        "title_block_insert": ("Put a title block on a layout and fill its attributes; with path it is first brought in from that file.",
                               {"layout": "", "path?": "full path of the title block drawing", "block?": "block name (in that file, or already defined)",
                                "at?": "[x,y] on paper, default [0,0]", "scale?": "", "rotation_deg?": "", "attributes?": "{TAG: value, ...}",
                                "replace?": "redefine if already in the drawing", "layer?": ""}),
        "dynamic_block_set": ("Set dynamic block properties (visibility state, distances, flip...). get_block_properties lists them.",
                              {"handle": "", "properties": "{name: value, ...}"}),
    },
    "Drawing file and sheets": {
        "coordinate_system_set": ("Assign the drawing's coordinate system (the zone of Civil 3D's Drawing Settings) by its library "
                                  "code, or clear it. An unknown code is refused. Nothing is moved, rotated or scaled: only "
                                  "the statement of which system the drawing's coordinates are in changes. It is applied "
                                  "after the batch is committed (afterCommitSucceeded); read get_coordinate_system afterwards.",
                                  {"code": "library code from list_coordinate_systems, e.g. \"UTM84-36N\"; \"\" or \"none\" clears it"}),
        "layout_create": ("Create a layout (paper space tab).", {"name": ""}),
        "layout_delete": ("Delete a layout.", {"name": ""}),
        "layout_from_template": ("New layout copied from a layout of a template (.dwt/.dwg): its page setup, title block, viewports "
                                 "and notes, with the blocks, layers and styles they use (ones the drawing has are kept).",
                                 {"path": "full path of the template", "layout?": "layout in the template (default: its first)",
                                  "name?": "new layout name (default: the template layout's)", "if_exists?": "error (default) | replace"}),
        "page_setup_set": ("Page setup of a layout: a named page setup, plot device, paper, plot style, rotation, scale.",
                           {"layout": "", "page_setup?": "named page setup to apply first", "device?": "e.g. 'DWG To PDF.pc3'",
                            "paper?": "words of a paper size, e.g. 'ISO full bleed A1'", "plot_style?": "e.g. monochrome.ctb",
                            "rotation?": "0 | 90 | 180 | 270",
                            "scale?": "'1:1' | 'fit' (the layout's extents, e.g. its title block border, scaled to the paper and centred; plot_pdf keeps it) | '1:N'", "center?": ""}),
        "sheet_index_table": ("Sheet index: for each layout (tab order) the sheet number, title and revision read from the title "
                              "block's attributes; drawn as a table when 'at' is given. Values not found stay blank and are reported.",
                              {"at?": "[x,y] top-left of the table (omit to only read)", "layout?": "paper-space layout to draw on (default: model space)",
                               "layouts?": "[name], default: all in tab order", "title_block?": "block name, default: the attributed block on most layouts",
                               "number_tag?": "tag or [tags], default SHEET_NO, DWG_NO, DRAWING_NO...", "title_tag?": "tag or [tags] (several are joined)",
                               "revision_tag?": "default REV, REVISION...", "extra_tags?": "[tag] more columns", "title?": "default 'SHEET INDEX'",
                               "text_height?": "", "row_height?": "", "column_width?": "", "layer?": ""}),
        "viewport_create": ("Create a viewport on a layout showing a model area at a scale. Give the area as window (fitted unless "
                            "scale is given), as view_center + scale, or as a named view.",
                            {"layout": "", "at": "[x,y] centre on paper (mm)", "width": "on paper", "height": "on paper",
                             "window?": "[xmin, ymin, xmax, ymax] in model space", "view_center?": "[x,y] in model space", "view?": "named view",
                             "scale?": "\"1:500\" (paper mm to drawing units)", "custom_scale?": "paper units per drawing unit, instead of scale",
                             "twist_deg?": "view twist (counter-clockwise), e.g. to run an alignment along the sheet",
                             "lock?": "", "freeze_layers?": "layers frozen in this viewport only", "layer?": ""}),
        "viewport_set": ("Change a viewport: position, size, model area, scale, twist, lock, layers frozen in it.",
                         {"handle": "", "at?": "", "width?": "", "height?": "", "window?": "", "view_center?": "", "view?": "",
                          "scale?": "", "custom_scale?": "", "twist_deg?": "", "lock?": "", "on?": "switch the viewport on/off",
                          "freeze_layers?": "", "thaw_layers?": ""}),
        "view_create": ("Save a model-space area as a named view (for viewports and plotting).",
                        {"name": "", "window": "[xmin, ymin, xmax, ymax]", "twist_deg?": "", "if_exists?": "error (default) | replace"}),
        "drawing_save": ("Save the drawing; runs after the batch is committed. No path: save in place. path: Save As (the open drawing "
                         "continues under the new name). path + copy:true: write a copy and keep working in the original. format dxf: export. "
                         "version: an older DWG / DXF release (as a copy, Save As or DXF). handles: write only those model-space objects "
                         "(WBLOCK of a selection) to a new DWG or DXF.",
                         {"path?": "full path", "copy?": "default false", "format?": "dwg (default) | dxf", "overwrite?": "default false",
                          "version?": "current (default, 2018 format) | 2013 | 2010 | 2007 | 2004 | 2000 | r12 (DXF only); Civil 3D objects become proxies in older releases",
                          "handles?": "model-space objects to write alone (with the layers, blocks and styles they use)",
                          "base_point?": "[x,y,z] insertion base of a selection, default origin", "precision?": "DXF decimal places 0-16, default 16"}),
        "plot_pdf": ("Plot to PDF with 'DWG To PDF.pc3'; runs after the batch is committed. One layout (path + layout), several "
                     "layouts as one multi-sheet PDF (path + layouts), or one PDF per layout (folder + layouts). Model space is plotted "
                     "to its extents, fitted to the paper; a layout keeps its own page setup (paper, scale). One multi-sheet PDF needs the same paper and "
                     "orientation on every layout (an AutoCAD plot-engine limit); use folder for mixed sizes.",
                     {"path?": "full path ending in .pdf", "layout?": "default: the current tab",
                      "layouts?": "list of layout names, or \"all\"", "folder?": "folder for one PDF per layout ('<drawing> - <layout>.pdf')",
                      "paper?": "words of a paper size, e.g. 'A1' or 'ISO full bleed A3'", "plot_style?": "e.g. monochrome.ctb",
                      "overwrite?": "default false"}),
        "publish_pdf": ("Publish several layouts into ONE PDF even when their paper sizes differ (A0 and A1 together), with AutoCAD's "
                        "Publish; each page uses its layout's own page setup. Runs after the batch is committed; the drawing must "
                        "have been saved once.",
                        {"path": "full path ending in .pdf", "layouts?": "list of layout names, or \"all\" (default)", "overwrite?": "default false"}),
        "publish_dwf": ("Publish layouts into ONE multi-sheet DWF (.dwf, 'DWF6 ePlot.pc3') or DWFx (.dwfx, XPS compatible), with AutoCAD's "
                        "Publish, no dialog; each sheet uses its layout's own page setup. Runs after the batch is committed. Publish reads "
                        "the drawing from disk: put drawing_save before it in the same batch when layouts are new or changed.",
                        {"path": "full path ending in .dwf or .dwfx", "layouts?": "list of layout names, or \"all\" (default)", "overwrite?": "default false"}),
        "layer_viewport_set": ("Override layer properties in one layout viewport only (the VP columns of the Layer Manager): "
                               "colour, linetype, lineweight, transparency, plot style; or remove the overrides.",
                               {"viewport": "viewport handle (list_viewports)", "layers": "list of layer names", "color?": ACI,
                                "linetype?": "", "lineweight?": "mm", "transparency?": "percent", "plot_style?": "STB drawings", "reset?": "true: remove overrides first"}),
    },
    "External references and underlays": {
        "xref_attach": ("Attach (or overlay) a drawing as an external reference. A drawing with Civil 3D objects is attached with "
                        "Civil 3D's -XREF command after the commit (named after the file, current space and layer; check with list_xrefs).",
                        {"path": "full path to a .dwg", "name?": "", "at?": "[x,y,z] default origin", "rotation_deg?": "", "scale?": "",
                         "overlay?": "default false (attach); overlay: not carried into drawings that reference this one",
                         "layer?": "", "layout?": ""}),
        "xref_clip": ("Clip an xref or block reference to a polygon or rectangle (XCLIP, showing the inside); or remove its clip. "
                      "An inverted clip is not possible through the API (use XCLIP > Invert clip in Civil 3D).",
                      {"handle": "", "points?": "[[x,y], ...] boundary", "rectangle?": "[xmin, ymin, xmax, ymax]",
                       "remove?": "true"}),
        "xref_reload": ("Reload xrefs (all when names is omitted); runs after the commit.", {"names?": "xref names"}),
        "xref_detach": ("Detach xrefs; runs after the commit.", {"names": "xref names"}),
        "xref_bind": ("Bind xrefs into the drawing; runs after the commit.", {"names": "xref names", "insert?": "true: plain names (Insert); default Bind (xref$0$ prefixes)"}),
        "underlay_attach": ("Attach a PDF page, a DWF / DWFx sheet or an image (png, jpg, tif, bmp, gif) as an underlay.",
                            {"path": "full path", "at?": "[x,y] lower-left, default origin",
                             "page?": "PDF page (default 1), or DWF sheet name (default Model; a published sheet is '<drawing>-<layout>')",
                             "scale?": "PDF scale factor, default 1", "width?": "image width in drawing units", "rotation_deg?": "", **DRAW_ON}),
    },
    "File exchange (export and import)": {
        "plot_image": ("Plot a model-space window, objects, the model extents or a layout to a PNG or JPG file with AutoCAD's "
                       "PublishToWeb plotters, no dialog; runs after the batch is committed. view_snapshot returns the same image to the client instead.",
                       {"path": "full path ending in .png or .jpg", "window?": "[[x1, y1], [x2, y2]] model-space area", "handles?": "objects to frame",
                        "margin?": "default 0.1", "layout?": "a paper layout (default Model)", "width?": "pixels, 320-8000 (default 1600)",
                        "overwrite?": "default false"}),
        "landxml_export": ("Write a LandXML 1.2 file (no dialog): TIN surfaces (points and faces), alignments (lines, curves, spirals) "
                           "with their profiles, gravity pipe networks (structures with inverts, pipes) and COGO points. Written after "
                           "the batch is committed. Units follow the drawing (meters or feet).",
                           {"path": "full path ending in .xml", "surfaces?": "list of names, or \"all\"", "alignments?": "list of names, or \"all\"",
                            "profiles?": "with the alignments' profiles (default true)", "pipe_networks?": "list of names, or \"all\"",
                            "network_type?": "storm | sanitary | water | other (default)", "points?": "\"all\" or a point group name",
                            "overwrite?": "default false"}),
        "landxml_import": ("Read a LandXML file: TIN surfaces (as surface_create_from), alignments rebuilt as tangents through the PIs "
                           "with free curves and spirals, their design profiles (PVIs and vertical curves) and COGO points. Compound "
                           "curves, alignments that start or end on a curve and surface (EG) profiles are reported in warnings; pipe "
                           "networks are not imported.",
                           {"path": "full path of the .xml", "surfaces?": "list of names, or \"all\"", "alignments?": "list of names, or \"all\"",
                            "profiles?": "with each alignment's ProfAlign profiles (default true)", "points?": "true: import the CgPoints",
                            "layer?": "", "style?": "alignment style", "label_set?": "alignment label set"}),
        "table_export": ("Write an AutoCAD table (draw_table, network_table, sheet_index_table) to CSV, UTF-8; runs after the batch is committed.",
                         {"handle": "the table", "path": "full path ending in .csv or .txt", "delimiter?": ", (default) ; | or tab",
                          "include_title?": "default true", "overwrite?": "default false"}),
        "drawing_import": ("Copy the model space of another DWG or DXF into this drawing's model space as plain objects (not a block), "
                           "with the layers, blocks and styles they use; existing layers and styles keep their settings. block_import brings a "
                           "file in as one block instead.",
                           {"path": "full path of a .dwg / .dwt / .dxf", "dx?": "move by", "dy?": "", "dz?": "",
                            "layer?": "put every imported object on this layer", "max_objects?": "default 200000",
                            "limit?": "handles listed in the receipt, default 200"}),
        "shapefile_export": ("Write AutoCAD points, polylines or closed polylines (polygons) to an ESRI shapefile with the Map 3D exporter "
                             "inside Civil 3D, no dialog; runs after the batch is committed. Civil 3D objects must be turned into "
                             "polylines first (alignment_to_polyline, feature lines).",
                             {"path": "full path ending in .shp", "geometry": "point | line | polygon (a shapefile holds one kind)",
                              "handles?": "objects to export", "layers?": "or: layer names to export (default everything)",
                              "overwrite?": "default false"}),
        "shapefile_import": ("Read an ESRI shapefile with the Map 3D importer, no dialog: features become points / polylines on a layer "
                             "and their attributes object data. Runs after the batch is committed and is not part of its rollback "
                             "(UNDO in Civil 3D).",
                             {"path": "full path of the .shp", "layer?": "default: the file name", "object_data?": "attributes as object data (default true)",
                              "table?": "object data table name, default the file name"}),
        "etransmit": ("Pack the drawing and everything it needs into one .zip, like eTransmit with one folder: the drawing as it is "
                      "now, xrefs (nested too), images, PDF / DWF / DGN underlays, SHX fonts, plot style tables and plotters. "
                      "References in every packed DWG are re-pathed to the package; transmittal.txt lists the files and anything "
                      "missing. Runs after the batch is committed. Data shortcut references: their source drawings (from the "
                      "current data shortcut project) are packed as they are; the receiver repairs the references to them.",
                      {"path": "full path ending in .zip", "version?": "save the DWGs as an older release: 2018 | 2013 | 2010 | 2007 | 2004 | 2000",
                       "include_fonts?": "default true", "include_plot_files?": "ctb / stb and pc3, default true",
                       "include_shortcut_sources?": "pack data shortcut source drawings, default true", "overwrite?": "default false"}),
        "surface_export": ("Write a surface to a file, no dialog, after the batch is committed: .tif = DEM (GeoTIFF grid, any surface "
                           "type, Civil 3D's ExportToDEM); .xyz / .txt / .csv = the TIN points; .stl = binary STL mesh (relative to a "
                           "local origin, faces up); .obj = Wavefront OBJ mesh. XYZ, STL and OBJ need a TIN surface.",
                           {"surface": "name", "path": "full path ending in .tif, .xyz, .txt, .csv, .stl or .obj",
                            "grid_spacing?": "DEM cell size in drawing units (required for .tif)",
                            "elevation?": "DEM cell value: sample (default, at the grid point) | average",
                            "null_elevation?": "DEM value for cells outside the surface", "coordinate_system?": "DEM only: required when the drawing has no coordinate system (a code from list_coordinate_systems); ignored when it has one",
                            "origin?": "[x, y, z] subtracted from every point (STL default: lower-left of the surface)",
                            "delimiter?": "XYZ: space (default) | , | ; | tab (.csv defaults to ,)",
                            "max_triangles?": "default 2000000", "overwrite?": "default false"}),
        "autocad_export": ("Export the drawing as plain AutoCAD (Civil 3D's -EXPORTTOAUTOCAD): Civil 3D objects exploded to lines, "
                           "text and blocks, readable without Civil 3D. Runs on the command line after the batch is committed and "
                           "finishes after the reply; check the file with file_info.",
                           {"path": "full path ending in .dwg (not the open drawing)", "bind_xrefs?": "default true", "overwrite?": "default false"}),
        "nwc_export": ("Export the drawing as a Navisworks cache (.nwc) with NWCOUT. Needs the Navisworks exporter for this Civil 3D "
                       "release; refused, saying what was found, when it is not installed. Runs on the command line after the batch "
                       "is committed and finishes after the reply; check the file with file_info.",
                       {"path": "full path ending in .nwc, without spaces (typed at NWCOUT's file name prompt)", "overwrite?": "default false"}),
    },
    "AutoCAD styles and set-up": {
        "text_style_create": ("Create (or update) a text style.",
                              {"name": "", "font?": "arial.ttf (default), romans.shx, ...", "height?": "0 = set per text (default)",
                               "width_factor?": "", "oblique_deg?": "", "set_current?": "", **IF_EXISTS}),
        "dim_style_create": ("Create (or update) a dimension style, starting from based_on or the current style.",
                             {"name": "", "based_on?": "", "text_style?": "", "text_height?": "", "arrow_size?": "",
                              "extension_offset?": "", "extension_beyond?": "", "text_gap?": "", "decimals?": "", "overall_scale?": "",
                              "linear_scale?": "", "text_above?": "true: text above the dimension line, aligned with it", "set_current?": "", **IF_EXISTS}),
        "mleader_style_create": ("Create (or update) a multileader style.",
                                 {"name": "", "based_on?": "", "text_style?": "", "text_height?": "", "arrow_size?": "", "landing_gap?": "",
                                  "dogleg_length?": "0 = no dogleg", "set_current?": "", **IF_EXISTS}),
        "linetype_load": ("Load linetypes from a .lin file.", {"names": "e.g. [\"DASHED\", \"CENTER\"]", "file?": "default acadiso.lin (metric) / acad.lin"}),
        "annotation_scale_add": ("Add an annotation scale (paper mm to drawing units) and optionally make it current.",
                                 {"scale": "\"1:500\"", "name?": "default '1:500'", "set_current?": ""}),
        "layer_state_save": ("Save the current layer settings (on, frozen, locked, plot, colour, linetype...) as a layer state.",
                             {"name": "", "description?": "", **IF_EXISTS}),
        "layer_state_restore": ("Restore a saved layer state.", {"name": ""}),
        "purge": ("Remove unused blocks, layers, linetypes, styles and regapps (repeated until nothing more is unused).",
                  {"kinds?": "blocks | layers | linetypes | text_styles | dim_styles | mleader_styles | table_styles | regapps (default all)",
                   "list_only?": "report what is unused without removing it"}),
    },
    "Terrain": {
        "cogo_points_add": ("Add COGO points (next free numbers unless number is given), optionally with a style, label style, layer "
                            "and into a point group's include list (group created if missing).",
                            {"points": "[{x, y, z?, description?, name?, number?}, ...]", "style?": "point style", "label_style?": "point label style",
                             "layer?": "", "point_group?": ""}),
        "cogo_points_edit": ("Change many COGO points in one operation (Civil 3D's collection setters): elevation (value, offset or from a "
                             "surface), raw description, description format, style, label style, layer, marker / label rotation, scale, "
                             "lock, tooltips, label visible / pinned, re-apply description keys, reset labels or clear label overrides. "
                             "Points: numbers, point_group and / or all. notChanged lists points Civil 3D could not change (e.g. outside the surface).",
                             {"numbers?": "[number or \"1-100\" range, ...]", "point_group?": "", "all?": "",
                              "elevation?": "", "elevation_offset?": "added to each elevation", "elevation_from_surface?": "surface name",
                              "raw_description?": "", "description_format?": "e.g. $*", "style?": "point style", "label_style?": "point label style",
                              "layer?": "", "marker_rotation_deg?": "", "label_rotation_deg?": "", "scale_xy?": "", "scale_z?": "",
                              "locked?": "", "tooltips?": "", "label_visible?": "", "label_pinned?": "",
                              "apply_description_keys?": "", "reset_labels?": "all | location | rotation", "clear_label_overrides?": ""}),
        "points_renumber": ("Renumber COGO points by an offset, sequentially from a start number, or by an explicit map. Swaps and shifts "
                            "inside the selection work; a number held by a point outside it is refused unless on_conflict: next.",
                            {"offset?": "whole number added to each (with numbers / point_group / all)", "start?": "first new number (with a selection)",
                             "step?": "with start, default 1", "map?": "{\"old\": new, ...}",
                             "numbers?": "[number or \"1-100\" range, ...] the points to renumber", "point_group?": "", "all?": "",
                             "on_conflict?": "error (default) | next (the point takes the next free number)"}),
        "point_group_set": ("Change a point group: name, description, UDP classification, elevation / raw description overrides "
                            "(false turns one off), point / label style overrides ('' turns one off).",
                            {"group": "", "new_name?": "", "description?": "", "udp_classification?": "all | none | classification name",
                             "elevation_override?": "fixed elevation, or false", "raw_description_override?": "fixed text, or false",
                             "point_style?": "", "label_style?": ""}),
        "description_key_delete": ("Remove description keys from a key set.",
                                   {"code?": "", "codes?": "[code, ...]", "key_set?": "default 'Default'"}),
        "description_key_order": ("Set the order Civil 3D searches description key sets in (first match wins); sets not named follow.",
                                  {"order": "[key set name, ...]"}),
        "cogo_point_set": ("Change one COGO point.", {"number": "", "x?": "", "y?": "", "z?": "", "description?": "", "name?": ""}),
        "cogo_points_remove": ("Remove COGO points.", {"numbers": "list of point numbers"}),
        "surface_create": ("Create a TIN surface, optionally from points.",
                           {"name": "", "points?": "[[x,y,z], ...]", "style?": "", "layer?": "", "description?": ""}),
        "surface_add_points": ("Add points to a TIN surface.", {"name": "", "points": "[[x,y,z], ...]"}),
        "surface_add_breaklines": ("Add breaklines to a TIN surface, from points or from existing feature lines / 3D polylines "
                                   "(handles) - the way to grade a pad or channel.",
                                   {"name": "", "lines?": "[[[x,y,z], ...], ...] one list of points per breakline",
                                    "handles?": "existing feature lines, 3D polylines or lines",
                                    "type?": "standard (default) | non_destructive | proximity"}),
        "surface_add_boundary": ("Add a boundary to a surface.",
                                 {"name": "", "points": "[[x,y], ...]", "type?": "outer (default) | hide | show | data_clip",
                                  "non_destructive?": "default true"}),
        "surface_rebuild": ("Rebuild a surface.", {"name": ""}),
        "surface_extract": ("Extract drawing objects from a TIN surface: contours at an interval (optionally between low and high) or at "
                            "given elevations, major/minor contours, border, watersheds, grid lines.",
                            {"surface": "", "what": "contours | contours_at | major_contours | minor_contours | border | watershed | gridded",
                             "interval?": "for contours", "low?": "", "high?": "", "elevations?": "for contours_at",
                             "mode?": "plan (default, flat) | model (3D)", "layer?": ""}),
        "surface_volume_create": ("Create a TIN volume surface between two surfaces and return cut / fill / net volumes.",
                                  {"name": "", "base": "base surface", "comparison": "comparison surface"}),
        "feature_line_create": ("Create a feature line from 3D points.",
                                {"name": "", "points": "[[x,y,z], ...]", "closed?": "", "site?": "created if missing", "layer?": ""}),
        "feature_line_edit": ("Edit a feature line: elevations from a surface, at vertices (index from get_feature_line) or raised by an "
                              "amount; PIs and elevation points inserted or deleted; curve radii at vertices.",
                              {"handle?": "", "feature_line?": "name", "from_surface?": "", "include_intermediate?": "default true",
                               "elevations?": "[{index, elevation}]", "raise?": "add to every elevation", "insert_pis?": "[[x,y,z]]",
                               "delete_pis?": "[[x,y]] (nearest PI within 0.01)", "insert_elevation_points?": "[[x,y,z]]",
                               "delete_elevation_points?": "[[x,y]]", "radii?": "[{index, radius}]"}),
        "points_export": ("Write COGO points (all, or one point group) to a file in one of the drawing's point file formats; "
                          "runs after the batch is committed.",
                          {"path": "full path ending in .txt, .csv, .prn, .pnt, .xyz, .nez, .auf, .asc or .dat",
                           "format": "see list_point_file_formats", "point_group?": "", "overwrite?": "default false"}),
        "udp_create": ("Define user-defined properties for points or parcels in a classification (created if missing).",
                       {"for?": "point (default) | parcel", "classification": "",
                        "properties": "[{name, type?: string|double|integer|boolean|enum, values?: enum values, default?, "
                                      "description?, min?, max?, data_type?: Double|Distance|Elevation|Area|Percent|...}]"}),
        "points_import": ("Import a point file (survey) with one of the drawing's point file formats, optionally into a point "
                          "group (created if missing). Description keys apply as in Civil 3D.",
                          {"path": "full path of the .txt/.csv/.pnt file", "format": "see list_point_file_formats, e.g. 'PENZD (comma delimited)'",
                           "point_group?": ""}),
        "point_group_create": ("Create (or with if_exists: replace, re-query) a point group. Filters take Civil 3D's lists and "
                               "wildcards, e.g. include_raw_descriptions: 'MH*,IL*', include_numbers: '1-100,205'.",
                               {"name": "", "description?": "", "include_all?": "", "include_numbers?": "", "include_raw_descriptions?": "",
                                "include_full_descriptions?": "", "include_names?": "", "include_elevations?": "e.g. '>10'",
                                "exclude_numbers?": "", "exclude_raw_descriptions?": "", "exclude_names?": "", "exclude_elevations?": "",
                                "custom_query?": "Civil 3D query text instead of the filters, e.g. \"(RawDescription='MH*') AND (PointElevation>10)\"",
                                "point_groups?": "[group names] whose points this group takes",
                                "point_style?": "override", "label_style?": "override (list_styles kind point_label)",
                                "if_exists?": "error (default) | replace"}),
        "description_key_create": ("Add a description key (code, e.g. 'MH*') to a key set (created if missing) with the point "
                                   "style, label style and layer it applies.",
                                   {"code": "", "key_set?": "default 'Default'", "format?": "full description, default $*",
                                    "point_style?": "", "label_style?": "", "layer?": "", "apply_to_points?": "re-apply keys to all points",
                                    "scale_parameter?": "description parameter number that scales the marker", "fixed_scale?": "",
                                    "apply_drawing_scale?": "", "scale_xy?": "apply the scale in XY", "scale_z?": "apply the scale in Z",
                                    "marker_rotation_parameter?": "parameter number", "fixed_marker_rotation_deg?": "",
                                    "label_rotation_parameter?": "parameter number", "fixed_label_rotation_deg?": "",
                                    "rotation_direction?": "clockwise | counterclockwise",
                                    "if_exists?": "error (default) | replace"}),
        "surface_analysis_set": ("Elevation, slope or slope-arrow banding of a surface: ranges with colours (or 'count' equal "
                                 "ranges), and optionally turn that display on in a surface style and give it to the surface.",
                                 {"surface": "", "type?": "elevations (default) | slopes | slope_arrows",
                                  "ranges?": "[{min, max, color?: ACI}, ...] elevations in drawing units, slopes in percent",
                                  "count?": "default 8 (without ranges)", "max_slope?": "percent, default 30 (slopes without ranges)",
                                  "show_in_style?": "surface style to show the analysis in (changes that style for every surface using it)"}),
        "surface_waterdrop": ("Waterdrop (flow path) polylines downhill from points on a surface.",
                              {"surface": "", "points": "[[x,y], ...]", "kind?": "polyline2d (default) | polyline3d", "layer?": ""}),
        "surface_definition_add": ("Add data to a TIN surface's definition and rebuild it: contours (polylines at their elevation, "
                                   "or point lists), a DEM file, a point group, a point file, drawing objects, wall breaklines, a breakline (.flt) file.",
                                   {"surface": "", "kind": "contours | dem | point_group | point_file | drawing_objects | wall_breaklines | breakline_file",
                                    "format?": "point_file: see list_point_file_formats",
                                    "handles?": "contours / drawing objects", "lines?": "contours: [[[x,y,z], ...], ...]",
                                    "path?": "dem / point_file / breakline_file", "null_elevation?": "dem", "point_group?": "",
                                    "object_type?": "drawing_objects: points | lines | blocks | texts | faces | polyfaces",
                                    "maintain_edges?": "default true", "description?": "",
                                    "walls?": "[{handle, elevation | elevations: [per vertex] (absolute level of the wall's offset side), right_side?: default true}]",
                                    "mid_ordinate?": "default 1", "max_distance?": "supplementing; contours 100, others 0",
                                    "weeding_distance?": "contours 15, others 0", "weeding_angle?": "contours 4, others 0", "minimize_flat_areas?": "contours, default false", "rebuild?": "default true"}),
        "surface_set": ("A surface's build options: maximum triangle length (the fix for long edge triangles), maximum angle "
                        "between adjacent TIN lines, elevations excluded below / above, crossing breaklines; auto-rebuild and lock. "
                        "Values are read back; the surface is rebuilt.",
                        {"surface": "", "max_triangle_length?": "length, or false to turn it off", "max_angle?": "degrees, or false",
                         "exclude_below?": "elevation, or false", "exclude_above?": "elevation, or false",
                         "crossing_breaklines?": "first | last | average | none", "auto_rebuild?": "", "lock?": "",
                         "rebuild?": "default true (not when locked)"}),
        "surface_operations_set": ("Edit a surface's definition history: enable, disable, move or remove operations by index "
                                   "(get_surface_operations), then rebuild.",
                                   {"surface": "", "enable?": "[index]", "disable?": "[index]",
                                    "move?": "[{index, to: top | bottom | up | down}]", "remove?": "[index] (needs confirm: true)",
                                    "confirm?": "", "rebuild?": "default true"}),
        "surface_create_from": ("Create a surface from a LandXML file (TIN), a DEM (grid surface), a .tin file, a cropped area of "
                                "another surface, or a static copy of a corridor surface.",
                                {"name": "", "source": "landxml | dem | tin_file | crop | corridor", "path?": "landxml / dem / tin_file",
                                 "landxml_surface?": "default: the first in the file", "surface?": "crop: source surface",
                                 "points?": "crop: [[x,y], ...] polygon", "corridor?": "", "corridor_surface?": "",
                                 "style?": "", "layer?": "", "description?": ""}),
        "surface_snapshot": ("Create, rebuild or remove a surface's snapshot.", {"surface": "", "action?": "create (default) | rebuild | remove"}),
        "surface_solids_create": ("3D solids between a TIN surface and a depth below it, a fixed elevation or another surface; with "
                                  "file, written to a new DWG after the edit commits instead. Returns the solids' total volume.",
                                  {"surface": "", "mode": "depth | elevation | surface", "depth?": "", "elevation?": "", "bottom_surface?": "",
                                   "layer?": "existing layer, default 0", "color?": "ACI, default 256 (ByLayer)", "file?": ".dwg path",
                                   "overwrite?": "default false"}),
        "catchment_create": ("Create a catchment from a boundary on a surface, in a group (created if missing), with its flow path "
                             "traced downhill from a point or given; returns area, flow path length and time of concentration.",
                             {"name": "", "surface": "", "boundary?": "[[x,y,z], ...]", "handle?": "polyline boundary instead",
                              "group?": "default 'Catchments'", "style?": "", "layer?": "", "flow_from?": "[x,y] most distant point",
                              "flow_path?": "[[x,y,z], ...]", "runoff_coefficient?": "", "impervious_percent?": "0-100",
                              "network?": "for discharge_structure", "discharge_structure?": "structure name"}),
    },
    "Alignments": {
        "alignment_create": ("Create an alignment from PI points: fixed tangents, and at each interior PI a free curve, optionally "
                             "with entry/exit spirals (spiral-curve-spiral).",
                             {"name": "", "points": "[[x,y], ...]", "radius?": "curve radius at every PI",
                              "spiral_in?": "spiral length before every curve", "spiral_out?": "default = spiral_in",
                              "curves?": "per interior PI: radius, or {radius, spiral_in?, spiral_out?}, or null for no curve (overrides radius)",
                              "spiral_type?": "Clothoid (default) | CubicParabola | Bloss | ...", "site?": "default siteless",
                              "layer?": "", "style?": "", "label_set?": "", "description?": ""}),
        "alignment_set": ("Station equations, design speeds and (offset alignments) widenings of an alignment.",
                          {"alignment": "", "station_equations?": "[{back: raw station back, ahead, type?: increasing|decreasing}]",
                           "clear_station_equations?": "", "design_speeds?": "[{station, speed, comment?}]", "clear_design_speeds?": "",
                           "widenings?": "offset alignments only: [{start, end, offset}]"}),
        "alignment_connected_create": ("A connected alignment (curb return) joining two alignments at given stations with an arc "
                                       "or a spiral-curve group. Building block of an intersection (the intersection wizard is not in the API).",
                                       {"name": "", "incoming": "alignment", "incoming_station": "", "outgoing": "alignment", "outgoing_station": "",
                                        "radius": "", "curve_group?": "Arc (default) | SCS | SSCS | SCSS | SSCSS | CCC",
                                        "spiral_in?": "", "spiral_out?": "", "offset_in?": "", "offset_out?": "", "overlap_in?": "default 1", "overlap_out?": "default 1",
                                        "greater_than_180?": "", "site?": "", "layer?": "", "style?": "", "label_set?": ""}),
        "alignment_from_polyline": ("Create an alignment from an existing polyline (handle), optionally with curves between "
                                    "its tangents.",
                                    {"name": "", "handle": "polyline", "add_curves?": "default false", "erase_polyline?": "default false",
                                     "site?": "", "layer?": "", "style?": "", "label_set?": "", "description?": ""}),
        "alignment_offset_create": ("Create an offset alignment (negative offset = left), optionally for a station range.",
                                    {"name": "", "parent": "", "offset": "", "start_station?": "", "end_station?": "", "style?": ""}),
        "alignment_geometry_edit": ("Change the geometry of an existing alignment through its PIs, keeping the alignment (name, "
                                    "profiles, views, labels) and its starting station: move a PI, set or remove the curve at a PI "
                                    "(radius, spirals), insert or delete a PI, or replace every PI. Tangent - curve - tangent layouts; "
                                    "offset and curb-return alignments are refused. The reply lists the PIs before and after.",
                                    {"alignment": "",
                                     "edits?": "[{action: move_pi {pi, to, radius?} | set_curve {pi, radius?, spiral_in?, spiral_out?} | "
                                               "remove_curve {pi} | insert_pi {after, at, radius?} | delete_pi {pi}}] in order; pi 1 = start",
                                     "points?": "[[x,y], ...] replace every PI", "radius?": "with points: at every interior PI",
                                     "curves?": "with points: per interior PI, radius or {radius, spiral_in?, spiral_out?} or null",
                                     "spiral_in?": "with points + radius", "spiral_out?": ""}),
        "superelevation_slope_set": ("Change the cross slope of one lane or shoulder at an existing superelevation critical "
                                     "station (see get_superelevation).",
                                     {"alignment": "", "station": "", "slope_percent": "e.g. -2.5",
                                      "segment?": "RightInLaneCrossSlope (default) | RightOutLaneCrossSlope | LeftInLaneCrossSlope | "
                                                  "LeftOutLaneCrossSlope | ...ShoulderCrossSlope", "tolerance?": "default 0.01"}),
        "profile_create": ("Create a layout profile from PVIs on an alignment, with vertical curves where asked.",
                           {"alignment": "", "name": "", "pvis": PVIS, **PROFILE_STYLE}),
        "profile_pvis_set": ("Add, change (elevation and/or curve) or remove PVIs of a layout profile. A PVI within 0.001 of a given "
                             "station is changed; otherwise one is added. Changing only the elevation keeps the PVI's vertical curve "
                             "(curvesKept); give curve (or length / k / radius / lengths) to replace it, curve: 'none' to remove it. "
                             "A curve that cannot be made fails the edit (nothing is applied).",
                             {"alignment": "", "profile": "", "pvis?": PVIS + "; elevation optional when changing", "remove?": "[station, ...]"}),
        "profile_from_surface": ("Create a surface (existing ground) profile.", {"alignment": "", "surface": "", "name": "", **PROFILE_STYLE}),
        "profile_derive": ("A profile from another object: a corridor feature line (kind corridor_feature_line), an offset alignment's "
                           "profile at a cross slope (offset_slope), or a static layout copy of a corridor or offset profile (static_copy).",
                           {"kind": "corridor_feature_line | offset_slope | static_copy", "name": "",
                            "alignment?": "for corridor_feature_line and static_copy", "corridor?": "", "baseline?": "default: first",
                            "code?": "feature line code, e.g. ETW", "index?": "which feature line of that code, default 0",
                            "offset_alignment?": "for offset_slope", "profile?": "source profile (offset_slope: the parent's profile)",
                            "slope_percent?": "for offset_slope, e.g. -2", **PROFILE_STYLE}),
        "profile_view_create": ("Create a profile view of an alignment (shows all its profiles).",
                                {"alignment": "", "at": "[x,y] lower-left insertion point", "name?": "", "style?": "",
                                 "band_set?": "name, or auto (Standard when it has bands, else the band set with Elevation in its name; default: Standard or the first set)"}),
        "profile_views_create": ("Several profile views of one alignment, each covering 'length' of stations, laid out in rows or columns.",
                                 {"alignment": "", "at": "[x,y] insertion point", "length": "stations per view", "per_row?": "default 5",
                                  "gap_x?": "default 50", "gap_y?": "default 50", "order?": "rows (default) | columns",
                                  "start_corner?": "UpperLeft (default) | LowerLeft | UpperRight | LowerRight", "name?": "", "style?": "", "band_set?": ""}),
        "profile_views_stacked_create": ("Stacked profile views of an alignment (2-10 views one above the other sharing stations), "
                                         "with top / middle / bottom view styles.",
                                         {"alignment": "", "at": "[x,y] insertion point", "views?": "default 3", "gap?": "between views",
                                          "top_style?": "", "middle_style?": "default: top_style", "bottom_style?": "default: top_style",
                                          "name?": "", "band_set?": ""}),
        "profile_view_overrides_set": ("Per-view display of the profiles and network parts in one profile view: hide/show (draw) "
                                       "and an override style, by name or handle (get_profile_view_overrides). A hidden network part leaves the list; "
                                       "show it again with profile_view_add_parts.",
                                       {"profile_view": "", "profiles?": "[{names?: [..] (default: all), draw?, style? ('' = own style)}]",
                                        "pipes?": "same, gravity pipes", "structures?": "same", "pressure_pipes?": "same (2025+)",
                                        "fittings?": "same (2025+)", "appurtenances?": "same (2025+)"}),
        "profile_hatch_set": ("Hatch areas of a profile view between an upper and a lower profile (cut/fill, trench), with a shape style.",
                              {"profile_view": "", "add?": "[{name, upper, lower, shape_style?}]", "remove?": "[name]"}),
        "superelevation_view_create": ("A superelevation view (lane slopes along stations) of an alignment; empty where it has no superelevation data.",
                                       {"alignment": "", "at": "[x,y]", "name?": "default '<alignment> - Superelevation'",
                                        "description?": "", "layer?": "", "style?": "superelevation view style"}),
        "profile_view_add_parts": ("Show network parts in a profile view.",
                                   {"profile_view": "", "pipe_network?": "gravity network name", "pressure_network?": "", "handles?": "individual parts",
                                    "pipe_names?": "filter gravity pipes by name", "structure_names?": "filter gravity structures by name"}),
        "profile_view_labels_add": ("Label the network parts shown in a profile view: gravity pipes and structures, pressure pipes, "
                                    "fittings and appurtenances. Parts already labelled in that view are skipped, so a re-run adds nothing. "
                                    "Show parts first with profile_view_add_parts.",
                                    {"profile_view": "", "pipe_network?": "only this gravity network (default: every network shown)",
                                     "pressure_network?": "only this pressure network", "pipes?": "true", "structures?": "true",
                                     "fittings?": "true", "appurtenances?": "true", "ratio?": "where along each pipe, 0-1 (default 0.5)",
                                     "pipe_style?": "pipe_label style", "structure_style?": "structure_label style",
                                     "pressure_pipe_style?": "pressure_pipe_label style", "fitting_style?": "pressure_fitting_label style",
                                     "appurtenance_style?": "pressure_appurtenance_label style"}),
        "sample_lines_create": ("Create sample lines on an alignment (the group is created if missing).",
                                {"alignment": "", "group": "", "stations?": "[station, ...]", "interval?": "every N along the alignment",
                                 "prefix?": "default 'SL-'", "left_width?": "m, default 20", "right_width?": "m, default 20"}),
        "sample_sources_set": ("Choose which sources (surfaces, corridors, corridor surfaces, networks) a sample line group samples, so "
                               "sections exist for get_sections and section views.",
                               {"alignment": "", "group": "", "sources?": "source names, default: all", "sampled?": "default true"}),
        "material_list_create": ("A material list on a sample line group (earthwork and structure quantities): materials from surfaces "
                                 "(with a condition) and/or corridor shapes; the surfaces are switched to sampled. Read the result with get_material_volumes.",
                                 {"alignment": "", "group": "", "name": "",
                                  "materials": "[{name, type?: earthwork (default)|cut|fill|cut_fill|structure, items: [{surface, condition?: "
                                               "above|below|base|compare|include|exclude} | {corridor, shape: shape code}], cut_factor?, fill_factor?, refill_factor?}]",
                                  "method?": "average_end_area (default) | prismoidal | composite", "if_exists?": "error (default) | replace"}),
        "section_volume_tables": ("A total-volume or material table on every section view of a sample line group, for a material list.",
                                  {"alignment": "", "group": "", "material_list": "", "type?": "total (default) | material",
                                   "offset_x?": "", "offset_y?": ""}),
        "section_views_create": ("Create a section view for every sample line of a group, laid out in a grid. All section sources of the "
                                 "group (surfaces, corridors, networks) are sampled first.",
                                 {"alignment": "", "group": "sample line group", "at": "[x,y] lower-left of the first view",
                                  "columns?": "default 5", "spacing_x?": "default 80", "spacing_y?": "default 50"}),
    },
    "Corridors": {
        "assembly_import": ("Import an assembly from another drawing (.dwg / .dwt, read without opening it) or a tool catalog (.atc "
                            "item), e.g. the office's standard road assemblies.",
                            {"name": "name in this drawing", "path": "full path of the .dwg / .dwt / .atc", "at": "[x,y] where it is drawn",
                             "source?": "assembly name in that drawing (default: name)", "item_id?": "catalog item id (.atc only)",
                             "if_exists?": "error (default) | skip"}),
        "assembly_edit": ("Change an existing assembly: remove, replace, insert or mirror subassemblies, and set subassembly "
                          "parameters (lane width, slopes, curb sizes; keys from list_assemblies with parameters: true). Order: "
                          "remove, replace, insert, mirror, parameters.",
                          {"assembly": "", "remove?": "[subassembly]", "replace?": "[{subassembly, class, name?}]",
                           "insert?": "[{class, name?, side?: Right | Left, after? | before? | attach_to?: subassembly}] (none: at the baseline)",
                           "mirror?": "[subassembly]", "parameters?": "[{subassembly, values: {key or display name: value}}]",
                           "rebuild_corridors?": "rebuild every corridor that uses the assembly (default false)"}),
        "assembly_create": ("Create an assembly from stock subassemblies, attached in the order given (each one to the end of the "
                            "previous one on its side).",
                            {"name": "", "at": "[x,y] where the assembly is drawn",
                             "type?": "UndividedCrownedRoad (default) | UndividedPlanarRoad | DividedCrownedRoad | DividedPlanarRoad | Railway | Other",
                             "subassemblies": "[{class: e.g. 'LaneSuperelevationAOR' or 'BasicLane', side?: Right | Left, name?}, ...]",
                             "style?": "assembly style (list_styles kind assembly; default: the drawing's)",
                             "code_set_style?": "code set style (list_styles kind code_set; default: the drawing's)"}),
        "corridor_create": ("Create a corridor: one baseline (alignment + design profile) and one region with an assembly; it is rebuilt at once.",
                            {"name": "", "alignment": "", "profile": "design profile", "assembly": "", "start_station?": "", "end_station?": "",
                             "baseline?": "name, default BL-1", "region?": "name, default RG-1"}),
        "corridor_surface_add": ("Add a corridor surface built from link codes.", {"corridor": "", "name": "", "link_codes?": "default ['Top']"}),
        "corridor_rebuild": ("Rebuild a corridor, or with all: true every corridor in one call (Civil 3D's RebuildAll).",
                             {"name?": "", "all?": ""}),
        "corridor_baseline_add": ("Add a baseline (alignment + profile) to a corridor, with a first region when an assembly is given.",
                                  {"corridor": "", "alignment": "", "profile": "", "name?": "default BL-n", "assembly?": "",
                                   "region?": "default RG-1", "start_station?": "", "end_station?": "", "rebuild?": "default true"}),
        "corridor_region_edit": ("Regions of a baseline: add, merge, split at a station, move start/end, add, delete or clear extra stations, "
                                 "assembly frequency, match another region, remove station overrides.",
                                 {"corridor": "", "baseline?": "default: first", "add?": "{name, assembly, start_station, end_station}",
                                  "merge?": "[first region, last region]", "region?": "region to change", "start_station?": "", "end_station?": "",
                                  "split_at?": "station", "add_stations?": "[station | {station, description}]", "delete_stations?": "[station]",
                                  "frequency?": "{tangents?, curves?, spirals?, profile_curves?, target_curves?, mod_curves?, mod_target_curves?, "
                                                "curve_option?: at_increment | by_curvature | both, target_curve_option?: none | at_increment | by_curvature, "
                                                "at_horizontal_geometry?, at_profile_geometry?, at_profile_high_low?, at_superelevation_critical?, "
                                                "at_offset_target_geometry?, adjacent_to_offset_target_ends?} (true / false for the at_ flags)",
                                  "clear_stations?": "remove every extra station of region", "remove_overridden?": "[station] drop overrides there",
                                  "match_from?": "region to copy settings from", "match_option?": "all (default) | assembly_and_target | frequency",
                                  "rebuild?": "default true"}),
        "corridor_overrides_set": ("Override subassembly parameters at chosen corridor frequency stations (e.g. a wider lane at a "
                                   "bus bay), or clear the overrides; each station is updated (Baseline.UpdateStation). Parameter keys: get_corridor_parameters.",
                                   {"corridor": "", "baseline?": "default: first", "subassembly": "name as in list_assemblies",
                                    "stations?": "[station] frequency stations (within 0.01)", "station_range?": "[start, end]: every frequency station in it",
                                    "values?": "{key or display name: value}", "clear?": "true (every override) or [key]",
                                    "rebuild?": "full corridor rebuild as well (default false: each station is updated)"}),
        "corridor_transitions_set": ("Transitions of subassembly parameters along a baseline (e.g. lane width 3.5 -> 5.0 over "
                                     "a station range): add or remove sets, replace all, import from / export to CSV.",
                                     {"corridor": "", "baseline?": "default: first",
                                      "sets?": "[{name, subassembly, region? (default first), name_type?: subassembly_name | class_name, "
                                               "side?: left | right, comment?, station_locked?, transitions: [{parameter, start_value, end_value, "
                                               "start_station?, end_station?, type?: linear | bay_taper | cubic_in | cubic_out | parabolic_in | "
                                               "parabolic_out | reverse_parabolic}]}]",
                                      "remove?": "[set name]", "replace?": "drop the existing sets first", "import_csv?": "full path",
                                      "export_csv?": "full path .csv, written after the commit", "overwrite?": "replace an existing export_csv file",
                                      "rebuild?": "default true"}),
        "corridor_baseline_set": ("Make a corridor baseline follow a grading feature line (plan and elevations).",
                                  {"corridor": "", "baseline?": "default: first", "feature_line": "handle", "rebuild?": "default true"}),
        "pay_items_set": ("Quantity take-off: open a pay item file, attach / remove pay item ids on objects, set pay items of "
                          "corridor feature-line codes.",
                          {"pay_item_file?": "{path, format?: csv (default) | transxml | florida_dot | takeoff_template, categorization?: path}",
                           "handles?": "objects", "add?": "[pay item id]", "remove?": "[pay item id]", "clear?": "",
                           "corridor_codes?": "[{corridor, code, pay_items: [id]}] (replaces that code's list; ids must exist in the open pay item file)"}),
        "quantity_report": ("Material quantity report of a sample line group's material list, written through an XSL stylesheet.",
                            {"alignment": "", "group": "sample line group", "material_list?": "default: the first",
                             "path": "full output path (.html, .htm, .xml, .txt or .csv), written after the commit", "stylesheet": "full path of an .xsl",
                             "overwrite?": "replace an existing report"}),
        "section_view_group_set": ("Section view groups: create one, set its group plot style, section label sets per source, update the "
                                   "layout after sample lines changed.",
                                   {"alignment": "", "group": "sample line group", "create_at?": "[x,y] make a new group of every sample line there (section_views_create places single views)",
                                    "section_view_group?": "default: the last",
                                    "plot_style?": "group plot style", "label_sets?": "[{source, label_set? (default: the first)}] section label set per section source",
                                    "update_layout?": ""}),
        "corridor_surface_set": ("Boundaries, masks, link and feature-line codes, breaklines, style and overhang correction of a corridor surface.",
                                 {"corridor": "", "surface": "corridor surface name", "feature_line_codes?": "[code] added as breaklines",
                                  "remove_feature_line_codes?": "[code]", "add_link_codes?": "[code | {code, breakline?}]",
                                  "remove_link_codes?": "[code]", "link_breaklines?": "{link code: true | false}",
                                  "style?": "surface style", "overhang_correction?": "none | top_links | bottom_links",
                                  "boundaries?": "[{name, extents: true | feature_line_code | points, type?: outside (default) | inside}]",
                                  "masks?": "[{name, feature_line_code | points}]", "rebuild?": "default true"}),
        "corridor_feature_line_export": ("Export a corridor feature line (by code, and index or side) as an alignment, a profile on "
                                         "an alignment, 3D polyline(s) or a static grading feature line.",
                                         {"corridor": "", "code": "", "as": "alignment | profile | polyline3d | grading_feature_line",
                                          "baseline?": "default: first", "index?": "default 0", "side?": "left | right",
                                          "name?": "needed for alignment / profile", "alignment?": "profile: the alignment to put it on",
                                          "alignment_type?": "Centerline (default) | Offset | CurbReturn | Utility | Rail",
                                          "site?": "created if missing; default: alignment in site 'Corridor Exports', feature line siteless "
                                                   "(objects sharing a site interact: a feature line over an alignment is flattened)",
                                          "split?": "polyline3d: one polyline per continuous piece", **PROFILE_STYLE}),
        "corridor_points_export": ("COGO points at the corridor's feature-line points (all point codes or the codes given), in a new point group.",
                                   {"corridor": "", "point_group": "new group name", "codes?": "point codes, default: all"}),
        "corridor_targets_set": ("Point subassembly targets (surface, width/offset, elevation/slope) of a baseline's regions at "
                                 "surfaces, alignments, profiles or drawing objects. Names from get_corridor_targets.",
                                 {"corridor": "", "baseline?": "default: first", "regions?": "default: all",
                                  "targets": "[{target: name or logical name, subassembly?: part of its name, surfaces? | alignments? | "
                                             "profiles?: [{alignment, profile}] | handles?, option?: Nearest | Farthest | Flattest | Steepest}]",
                                  "rebuild?": "default true"}),
        "corridor_slope_pattern_add": ("A slope pattern between two corridor feature lines.",
                                       {"corridor": "", "from": "{code, side? | index?, baseline?}", "to": "{code, side? | index?, baseline?}",
                                        "baseline?": "default for from/to", "style?": "slope pattern style (one is created if the drawing has none)",
                                        "start_station?": "", "end_station?": "", "clear?": "remove existing slope patterns first"}),
        "corridor_solids_export": ("3D solids (or bodies) from a corridor's shapes and/or links into this drawing, for the corridor, "
                                   "a baseline or a region (optionally a station range); returns the solids' total volume.",
                                   {"corridor": "", "baseline?": "", "region?": "", "start_station?": "region range", "end_station?": "",
                                    "shapes?": "default true", "links?": "default false", "bodies?": "default false (3D solids)",
                                    "sweep?": "default false", "include_codes?": "", "exclude_codes?": "", "layer?": ""}),
    },
    "Styles and presentation": {
        "labels_place": ("Place Civil 3D labels. Each item has a kind: station_offset {alignment, at}; alignment_geometry {alignment, "
                         "line_style?, curve_style?, spiral_style?} (every line/curve/spiral); surface_spot {surface, points}; "
                         "surface_slope {surface, points | from+to}; surface_contours {surface, line, interval?}; parcel_area {parcels?}; "
                         "profile_pvi / profile_crest / profile_sag / profile_tangent {profile_view, profile}; "
                         "station_elevation {profile_view, station, elevation}; note {at}. style? and marker_style? are optional.",
                         {"labels": "[{kind, ...}]"}),
        "label_style_create": ("Create (or replace) a label style made of text components. Contents use Civil 3D property fields; "
                               "get_style on an existing style shows the exact syntax.",
                               {"kind": "pipe_label | structure_label | pressure_pipe_label | ...", "name": "",
                                "components": "[{text, name?, height?: mm on paper, attachment?: MiddleCenter|BottomLeft|..., x_offset?: mm, y_offset?: mm} "
                                              "or {type: 'arrow'} (direction arrow; along a pipe it shows the flow), ...]",
                                "if_exists?": "fail (default) | skip | replace"}),
        "network_styles": ("Set the plan style and layer of every pipe and structure of a gravity network, and add plan labels.",
                           {"network": "", "pipe_style?": "", "structure_style?": "", "pipe_label_style?": "labels every pipe",
                            "structure_label_style?": "labels every structure", "pipe_layer?": "", "structure_layer?": "", "label_layer?": "",
                            "structure_label_dx?": "label offset from the structure, default 3", "structure_label_dy?": "default -3"}),
        "alignment_label_set": ("Replace the labels of alignments with a label set (e.g. one without station labels), optionally restyle them.",
                                {"alignments": "list of names", "label_set": "see list_styles kind alignment_label_set", "style?": "", "layer?": ""}),
        "profile_view_set": ("Change a profile view: style, station range, elevation range.",
                             {"profile_view": "", "style?": "", "station_start?": "", "station_end?": "", "elevation_min?": "", "elevation_max?": ""}),
        "style_copy": ("Copy a Civil 3D style under a new name, so the copy can be changed and the original kept (any kind list_styles "
                       "knows: label, object, band, band set, ...).",
                       {"kind": "as list_styles", "name": "existing style", "new_name": "", "if_exists?": "fail (default) | skip", "description?": ""}),
        "style_set": ("Set values of a Civil 3D style by path, as get_style lists them under 'settable': e.g. profile view "
                      "graph_style.vertical_exaggeration, bottom_axis.major_tick_style.interval, left_axis.title_style.text, "
                      "grid_style.grid_padding_left; surface contour_style.major_contour_interval; point marker_type. Annotation sizes "
                      "are in the drawing's plotted units (metres on paper in a metric drawing: 2.5 mm = 0.0025); angles in radians.",
                      {"kind": "as list_styles", "name": "", "values": "{path: value, ...}", "description?": ""}),
        "style_display_set": ("Change the display components of a style per view (visible, colour, layer, linetype, lineweight) or its "
                              "hatch components (pattern, angle, scale): e.g. hide a surface style's triangles, colour its major "
                              "contours, hatch a pipe style's section. get_style lists the components.",
                              {"kind": "as list_styles", "name": "", "view?": "plan (default) | model | profile | section",
                               "components": "[{component (or 'all'), part?: display (default) | hatch | marker | label, view?, visible?, "
                                             "color?, layer?, linetype?, lineweight?, linetype_scale?, pattern?, angle_deg?, scale?, spacing?, hatch_type?}]"}),
        "label_style_edit": ("Edit an existing label style without rebuilding it: its components (text contents, height, colour, "
                             "attachment, offsets, angle, visibility, border; rename, remove, add text components), its dragged state "
                             "(how its labels look once dragged from their anchor) and its leader.",
                             {"kind": "a label style kind of list_styles: pipe_label | structure_label | point_label | "
                                      "alignment_major_station_label | alignment_geometry_point_label | ...", "name": "",
                              "components?": "[{name, text?, height?: mm, color?, attachment?, x_offset?: mm, y_offset?: mm, angle_deg?, visible?, border?, rename?, remove?}]",
                              "add?": "[{name, text, height?, attachment?, x_offset?, y_offset?}]",
                              "dragged_state?": "{display?: composed | stacked_text, leader_attachment?: top_of_top_line | middle_of_top_line | "
                                                "middle | middle_of_bottom_line | bottom_of_bottom_line, leader_justification?, border?, "
                                                "border_type?: rectangular | rounded_rectangular | circular, background_mask?, gap?: mm, "
                                                "text_height?: mm, max_text_width?: mm (0 = no limit), color?, linetype?, lineweight?}",
                              "leader?": "{visible?, color?, linetype?, lineweight?, arrowhead_size?: mm, arrowhead_style?, shape?: straight | spline}"}),
        "style_transfer": ("Copy styles from another drawing or template into this one (import), or from this one into another "
                           "drawing / template (export, written after the batch commits; that file must not be open).",
                           {"direction": "import | export", "file": "full path of a .dwg / .dwt", "kind": "as list_styles",
                            "names": "style names", "conflict?": "ignore (default: keep what is there) | rename | override"}),
        "band_style_set": ("Change a band style's title and size (what the band writes at each station is set in Civil 3D's dialog).",
                           {"kind": "band_profile_data | band_pipe_network | ...", "name": "", "title?": "", "height?": "mm on paper",
                            "title_width?": "mm", "title_text_height?": "mm"}),
        "profile_view_bands": ("Replace the bands of a profile view: every band of a band set, or bands listed one by one "
                               "(each with an existing band style and its data source).",
                               {"profile_view": "", "band_set?": "a band set name, or auto (as profile_view_create); "
                                "imported with Civil 3D's own band-set import; profile data bands left without data get the alignment's first profile",
                                "rows?": "with band_set: data per imported row [{location?: bottom|top (default bottom), index: from 0, profile1?, profile2?, network?, gap?: mm}, ...]",
                                "readd_vertical_geometry?": "with band_set: re-add the rows from the first vertical-geometry row to the end, in order, "
                                "because imported vertical-geometry rows draw no labels; each keeps its style, profiles, data and settings (default true when Civil 3D's import was used). "
                                "After an import every row also gets the band set's show-labels back (labelsRestored), which the import turns off",
                                "bottom?": "[{type: profile_data|pipe_network|horizontal_geometry|vertical_geometry, style, "
                                "profile1?, profile2?, network?: gravity network (pipe_network bands), gap?: mm, label_start?, label_end?}, ...]",
                                "top?": "same"}),
    },
    "Gravity networks": {
        "pipe_network_create": ("Create an empty gravity pipe network.", {"name": "", "parts_list?": "name or handle", **NETWORK_PROPS}),
        "pipe_network_add": ("Add structures and straight pipes to a gravity network. A part is chosen by 'family' (words contained in "
                             "the family description) plus 'inner_diameter' (units as shown by list_gravity_parts) or 'size_index'. "
                             "Name endpoint structures for strict connections. Geometric matching skips ambiguous endpoints and reports them.",
                             {"network": "", "structures?": "[{id?, name?, description?, at:[x,y,z], family, inner_diameter? | size_index?, rotation_deg?, rim?, sump?, source_id?}, ...]",
                              "pipes?": "[{id?, name?, description?, start:[x,y,z], end:[x,y,z] (centreline points), family, inner_diameter? | size_index?, start_structure?, end_structure?, verify_bore_mm? (metric drawings), source_id?}, ...]",
                              "source?": "with source_id: the source model, stored on each part (get_source_tags)", "run?": "import run label",
                              "parts_list?": "default: the network's", "apply_rules?": "default false", "connect_tolerance?": "default 0.01"}),
        "pipe_curved_add": ("Add a curved gravity pipe between two points, by radius (and clockwise) or through a point.",
                            {"network": "", "start": "[x,y,z] centreline", "end": "[x,y,z]", "radius?": "", "clockwise?": "default false",
                             "through?": "[x,y] a point on the arc", "family?": "pipe family (list_gravity_parts)", "size_index?": "", "inner_diameter?": "alternative to size_index", "name?": "", "start_structure?": "name", "end_structure?": "name",
                             "parts_list?": "", "apply_rules?": "default false"}),
        "part_swap": ("Swap the gravity pipes or structures named by 'names' or 'handles' (one of them is required) to another family / size.",
                      {"network": "", "names?": "[part name]", "handles?": "[handle] (parts of this network)", "family": "pipe or structure family (list_gravity_parts)", "size_index?": "", "inner_diameter?": "alternative to size_index", "parts_list?": ""}),
        "parts_to_section_views": ("Show gravity network parts in every section view of a sample line group.",
                                   {"network": "", "alignment": "", "group": "", "names?": "[part name], default: all", "handles?": ""}),
        "pipe_set": ("Change one gravity pipe.",
                     {"handle": "", "start?": XYZ, "end?": XYZ,
                      "inner_diameter?": "nearest catalogue size, in the units of list_gravity_parts (mm in metric lists)", "description?": ""}),
        "structure_set": ("Change one gravity structure.",
                          {"handle": "", "location?": XYZ, "rim?": "", "sump?": "", "rotation_deg?": "", "description?": ""}),
        "source_tag_set": ("Store (or clear) where an object came from: source model, element ID in it, import run (XData of the "
                           "application C3DMCP; kept with the object through save and copy). Imports tag their objects themselves.",
                           {"items": "[{handle, source_id, source?, run?}, ...]", "source?": "default for every item", "run?": "",
                            "clear?": "true removes the tags of the items instead"}),
        "property_set": ("Set single Civil 3D settings that have no operation of their own; each is read back (before / after). "
                         "Only these can be set - Alignment: reference_point_station, station_index_increment, use_design_speed. "
                         "Profile: update_mode (Static | Dynamic). ProfileView: elevation_range_mode, elevation_min, elevation_max, "
                         "station_range_mode, station_start, station_end, split_profile_view, split_height. Pipe: flow_direction_method, "
                         "hold_on_resize_type, return_period, flow_rate, entry_loss, exit_loss, junction_loss, average_loss. Structure: "
                         "control_sump_by, sump_depth, rim_to_sump_height, automatic_rim_surface_adjustment, surface_adjustment_value, "
                         "structure_type, tailwater_condition, tailwater_elevation, known_capacity. Pipe / structure: known_flow. "
                         "Corridor: maximum_triangle_side_length, rebuild_automatic, region_lock_mode. SectionView: "
                         "is_offset_range_automatic, offset_left, offset_right, is_elevation_range_automatic, elevation_min, elevation_max. "
                         "Network: pipe_name_template, structure_name_template, pipe_plan_layer_name, pipe_profile_layer_name, "
                         "pipe_network_section_layer_name, structure_plan_layer_name, structure_profile_layer_name. PressurePipeNetwork: "
                         "pipe_name_template, fitting_name_template, appurtenance_name_template, pipe_run_name_template, pipe_plan_layer_name, "
                         "pipe_profile_layer_name, pipe_section_layer_name, fitting_plan_layer_name, appurtenance_plan_layer_name. "
                         "Surface: auto_rebuild, lock. SampleLine: lock_to_station. Alignment also: use_design_check_set, "
                         "design_check_set_name, use_design_criteria_file, criteria_file_name. Profile also: use_design_check_set, "
                         "design_check_set_name, use_design_criteria_file, design_speed_based. Enumerations take their "
                         "Civil 3D names (the error lists them); name, style and layer: object_set.",
                         {"handle": "", "properties": "{name: value, ...}"}),
        "surface_tin_edit": ("Edit a TIN surface's triangulation (each change is a surface edit in Civil 3D's definition; the surface "
                             "is rebuilt). Points are matched to the nearest TIN vertex within 'tolerance'; edges are picked by a point "
                             "on them. Order: add vertices, set elevations, move, add lines, swap, delete lines, delete vertices, raise, set inside. "
                             "Added vertices, deleted lines, deleted vertices and elevations set to one value each go in one surface operation.",
                             {"surface": "", "add_vertices?": "[[x,y,z], ...]", "set_elevations?": "[[x,y,new z], ...]",
                              "move_vertices?": "[[x,y,new x,new y], ...]", "add_lines?": "[[x1,y1,x2,y2], ...] between vertices",
                              "swap_edges?": "[[x,y] on the edge, ...]", "delete_lines?": "[[x,y] on the edge, ...]",
                              "delete_vertices?": "[[x,y], ...]", "raise?": "m, whole surface",
                              "raise_inside?": "[[x,y], ...] polygon", "raise_by?": "m, with raise_inside",
                              "set_inside?": "[[x,y], ...] polygon: every vertex inside gets set_elevation", "set_elevation?": "with set_inside",
                              "tolerance?": "default 0.05 m"}),
        "surface_simplify": ("Reduce a TIN surface's points (point removal or edge contraction) by a percentage and / or a maximum "
                             "elevation change, over the whole surface or a polygon.",
                             {"surface": "", "method?": "point_removal (default) | edge_contraction", "percent?": "of points to remove, 0-100",
                              "max_elevation_change?": "m", "region?": "[[x,y], ...]"}),
        "surface_smooth": ("Smooth a TIN surface inside a polygon by natural-neighbour interpolation, adding points on a grid, at "
                           "triangle centroids, at random or at edge midpoints.",
                           {"surface": "", "region": "[[x,y], ...]", "points?": "grid (default) | centroids | random | edge_midpoints",
                            "spacing?": "m, for grid", "spacing_y?": "", "orientation_deg?": "", "count?": "for random"}),
        "surface_minimize_flat_areas": ("Reduce flat triangles (e.g. from contours) by filling gaps, swapping edges and adding points.",
                                        {"surface": "", "fill_gaps?": "default true", "swap_edges?": "default true",
                                         "add_points_to_triangles?": "default true", "add_points_to_edges?": "default true"}),
        "surface_mask_add": ("Mask a surface's display inside or outside a closed polyline.",
                             {"surface": "", "name": "", "polyline": "handle of a closed polyline", "type?": "inside (default) | outside",
                              "description?": "", "mid_ordinate?": "for arcs, default 0.1 m"}),
        "alignment_reverse": ("Reverse an alignment's direction (stations run from the other end). An alignment with profiles needs confirm: true.",
                              {"alignment": "", "confirm?": ""}),
        "alignment_copy_to_site": ("Copy an alignment into a site.", {"alignment": "", "site": ""}),
        "alignment_to_polyline": ("Draw a polyline that follows an alignment (lines and arcs; spirals approximated by Civil 3D).",
                                  {"alignment": "", "layer?": ""}),
        "draw_spline": ("Draw a spline through points (fit points).",
                        {"points": "[[x,y,z], ...]", "degree?": "1-3, default 3", "closed?": "", **DRAW_ON}),
        "draw_ellipse": ("Draw an ellipse or elliptical arc.",
                         {"center": XYZ, "major_axis": "[dx, dy] from the centre to the end of the major axis",
                          "ratio": "minor / major, 0-1", "start_deg?": "", "end_deg?": "", **DRAW_ON}),
        "draw_wipeout": ("Draw a wipeout (masks what lies under it) from a closed outline.",
                         {"points": "[[x,y], ...] outline", **DRAW_ON}),
        "draw_field_text": ("Multiline text holding an AutoCAD field that updates itself: file name, dates, author, title, layout "
                            "name, or any field expression. Returns the evaluated value.",
                            {"at": XYZ, "field?": "filename | date | savedate | plotdate | author | title | layout",
                             "code?": "or a field expression %<...>%", "format?": "date format, default dd.MM.yyyy",
                             "prefix?": "text before", "suffix?": "text after", "height?": "default 2.5", "rotation_deg?": "", **DRAW_ON}),
        "group_create": ("Group drawing objects under a name (AutoCAD group).",
                         {"name": "", "handles": "[handle, ...]", "description?": "", "selectable?": "default true"}),
        "group_edit": ("Add or remove members of a group, change it, or ungroup (the objects stay).",
                       {"name": "", "add?": "[handle, ...]", "remove?": "[handle, ...]", "description?": "", "selectable?": "",
                        "ungroup?": "true removes the group"}),
        "alignment_labels_add": ("Add label groups along an alignment: stations (major, and minor between them), geometry points, PIs, "
                                 "design speeds, station equations, superelevation critical points.",
                                 {"alignment": "", "major_interval?": "m", "minor_interval?": "m, smaller than major",
                                  "geometry_points?": "true", "pis?": "true (arcs, spiral-curve-spirals, tangent-tangent PIs; tangent intersection label styles)",
                                  "design_speeds?": "true", "station_equations?": "true", "superelevation?": "true",
                                  "major_style?": "", "minor_style?": "", "geometry_style?": "", "pi_style?": "",
                                  "design_speed_style?": "", "station_equation_style?": "", "superelevation_style?": ""}),
        "profile_labels_add": ("Add profile label groups in a profile view: stations (major / minor), horizontal geometry points, "
                               "grade breaks, crest and sag curves, lines (grades).",
                               {"profile_view": "", "profile": "", "major_interval?": "m", "minor_interval?": "m, smaller than major",
                                "geometry_points?": "true", "grade_breaks?": "true", "curves?": "true", "lines?": "true",
                                "major_style?": "", "minor_style?": "", "geometry_style?": "", "grade_break_style?": "",
                                "curve_style?": "", "line_style?": ""}),
        "crossing_pipe_labels_add": ("Label the gravity pipes shown crossing a profile view (Civil 3D 2027 only; 2024 / 2025 refuse it).",
                                     {"profile_view": "", "network": "gravity network", "names?": "[pipe name], default: all shown",
                                      "style?": "pipe crossing profile label style"}),
        "section_labels_add": ("Labels in the section views of a sample line group: network parts (gravity pipes and structures, or "
                               "pressure pipes, fittings and appurtenances), label groups for one sampled source (offsets, grade "
                               "breaks, segments, corridor points), and sample line labels. Parts must be shown in the views "
                               "(parts_to_section_views) or sampled (sample_sources_set, pressure networks).",
                               {"alignment": "", "group": "sample line group", "section_views?": "[name or handle], default: all of the group",
                                "network?": "gravity or pressure network: label its parts", "pipes?": "default true", "structures?": "default true",
                                "fittings?": "default true", "appurtenances?": "default true", "ratio?": "pressure parts, 0-1, default 0.5",
                                "near?": "m, fittings / appurtenances this close to the sample line, default 0.5",
                                "source?": "sampled source name (surface, corridor...): label groups below", "major_offset?": "m",
                                "minor_offset?": "m, smaller than major", "grade_breaks?": "true", "segments?": "true", "corridor_points?": "true",
                                "sample_lines?": "true: label the group's sample lines in plan",
                                "pipe_style?": "", "structure_style?": "", "pressure_pipe_style?": "", "fitting_style?": "",
                                "appurtenance_style?": "", "major_offset_style?": "", "minor_offset_style?": "", "grade_break_style?": "",
                                "segment_style?": "", "corridor_point_style?": "", "sample_line_style?": ""}),
        "section_view_label_add": ("One label in a section view: offset-elevation at a point, or depth between two points.",
                                   {"section_view": "name or handle (list_section_views)", "type?": "offset_elevation (default) | depth",
                                    "offset?": "offset_elevation: m from the alignment (negative = left)", "elevation?": "offset_elevation",
                                    "from?": "depth: " + XY, "to?": "depth: " + XY, "style?": "offset elevation label style",
                                    "marker_style?": ""}),
        "catchment_labels_add": ("Area labels on catchments and / or labels on each segment of their flow paths.",
                                 {"names?": "[catchment name], default: all", "group?": "only this catchment group", "area?": "default true",
                                  "flow_segments?": "default false", "area_style?": "", "flow_style?": ""}),
        "segment_labels_add": ("Segment labels: parcel segments (parcel line / curve styles) or lines, arcs, polylines and feature lines "
                               "(general line / curve styles). One label per object at 'ratio'.",
                               {"handles?": "[handle, ...]", "all_parcel_segments?": "true", "ratio?": "0-1, default 0.5",
                                "line_style?": "", "curve_style?": ""}),
        "profile_grade_labels_add": ("Label the tangents (grades) of a profile in a profile view.",
                                     {"profile_view": "", "profile": "", "style?": "profile line label style"}),
        "spanning_pipe_label_add": ("One label spanning several gravity pipes of a run (e.g. total length and grade), in plan or in a profile view.",
                                    {"pipes": "[name or handle, ...] (2 or more)", "network?": "", "anchor?": "pipe the label sits on",
                                     "ratio?": "0-1 along the anchor, default 0.5", "profile_view?": "label in this profile view instead of plan",
                                     "style?": "pipe label style"}),
        "profile_view_depth_label_add": ("A depth label between two points in a profile view (elevation difference).",
                                         {"profile_view": "", "from": XY, "to": XY, "style?": ""}),
        "crossing_pressure_labels_add": ("Label the pressure pipes that cross a profile view's alignment (shown as crossings).",
                                         {"profile_view": "", "pressure_network": "", "ratio?": "", "style?": "pressure pipe label style"}),
        "command_run": ("Run one of a fixed list of AutoCAD commands that have no API, after the batch commits: audit (report), "
                        "audit_fix, regenall, purge_regapps, purge_zero_length, purge_empty_text, zoom_extents. It is queued on "
                        "Civil 3D's command line, is not part of the rollback (UNDO in Civil 3D undoes it) and is audited; check "
                        "its effect with a read.",
                        {"command": "audit | audit_fix | regenall | purge_regapps | purge_zero_length | purge_empty_text | zoom_extents"}),
        "udp_set": ("Write a user-defined property value on COGO points or parcels (definitions: udp_create / list_user_properties). "
                    "The value must fit the property's type; an enumeration takes one of its values.",
                    {"kind?": "point (default) | parcel", "property": "", "classification?": "needed when several have the property",
                     "value?": "one value for every item in points / parcels", "points?": "[point number, ...]",
                     "parcels?": "[parcel name or handle, ...]", "values?": "or: {point number or parcel name: value, ...}"}),
        "parcel_set": ("Change an existing parcel's number, address, tax ID or style (creating parcels is not in the Civil 3D API).",
                       {"parcel": "name or handle (list_parcels)", "number?": "", "address?": "", "tax_id?": "", "style?": "parcel style"}),
        "point_group_action": ("Lock, unlock or update a point group, or delete the COGO points it contains.",
                               {"group": "", "action": "lock | unlock | update | delete_points",
                                "confirm?": "true is required for delete_points"}),
        "pipe_break": ("Split a gravity pipe with a structure, keeping its grade: an existing structure, or a new one from the "
                       "network's parts list (family + inner_diameter / size_index, as in pipe_network_add). Returns both pipes; "
                       "the new pipe keeps the original's import tag (get_source_tags).",
                       {"pipe": PART, "network?": "", "at?": "[x, y] on the pipe in plan", "distance?": "or: plan distance from the start (m)",
                        "structure?": "existing structure (name or handle) instead of a new one", "family?": "new structure family",
                        "inner_diameter?": "", "size_index?": "", "structure_name?": "", "new_pipe_name?": "", "rotation_deg?": "",
                        "tolerance?": "how far 'at' may lie off the pipe in plan, default 0.5 m", "parts_list?": ""}),
        "parts_move": ("Move gravity pipes and structures to another network of the drawing.",
                       {"to_network": "", "pipes?": "[name or handle, ...]", "structures?": "[name or handle, ...]",
                        "network?": "the network the names are looked up in"}),
        "pipe_connect": ("Connect one end of a gravity pipe to a structure, or disconnect it.",
                         {"pipe": PART, "end": "start | end", "structure?": "name or handle (same network)",
                          "disconnect?": "true to disconnect instead", "force?": "connect even if Civil 3D's rules object", "network?": ""}),
        "pipe_regrade": ("Set a gravity pipe's slope holding its start or end invert (Civil 3D moves the other end).",
                         {"pipe": PART, "slope": "m/m, e.g. 0.005 = 0.5 %; negative falls towards the start",
                          "hold?": "start (default) | end", "network?": ""}),
        "pipe_end_adjust": ("Move a pipe end to the centre, inner wall or outer wall of the structure it is connected to.",
                            {"pipe": PART, "end": "start | end", "location?": "center | inner_wall (default) | outer_wall",
                             "offset?": "m", "network?": ""}),
        "structure_resize": ("Resize structures to the depth of their connected pipes (Civil 3D's own rule), or - with rim and / or "
                             "sump - resize junction structures to those levels (same part family; the levels are then pinned: automatic rim and sump control off). Returns rim / sump before and after.",
                             {"structure?": PART, "structures?": "[name or handle, ...]", "rim?": "m (with sump: levels mode)",
                              "sump?": "m", "network?": ""}),
        "parts_set": ("Change many parts of a gravity network at once: reference surface, reference alignment, description, and "
                      "re-apply the parts list design rules (after the new references). pipes / structures: \"all\" or a list; neither: every part.",
                      {"network": "", "pipes?": "\"all\" or [name or handle, ...]", "structures?": "\"all\" or [name or handle, ...]",
                       "reference_surface?": "", "reference_alignment?": "", "description?": "", "apply_rules?": ""}),
        "pipe_flow_direction": ("Set how a gravity pipe's flow direction is decided.",
                                {"pipe?": PART, "pipes?": "[name or handle, ...]",
                                 "method": "start_to_end | end_to_start | by_slope | bidirectional", "network?": ""}),
        "parts_list_add_family": ("Add a part family from the Civil 3D catalogue to a gravity parts list, with the sizes given "
                                  "(e.g. a shallow flat-top manhole for a sanitary list). Nothing changes if it is already there.",
                                  {"parts_list": "", "domain": "pipe | structure", "family": "exact family description, e.g. 'Cylindrical Junction Structure NF SI'",
                                   "sizes?": "[inner diameter or width, ...] in the catalogue units (mm)"}),
        "network_table": ("Draw a pipe or structure schedule of a network as an AutoCAD table (snapshot of the current data: draw "
                          "it again after changes). Pipes: from/to, size, material, length, slope, inverts. Structures: rim, "
                          "sump, depth, inverts in/out.",
                          {"network": "", "kind?": "pipes (default) | structures | pressure_pipes", "at": XY, "title?": "",
                           "text_height?": "", "row_height?": "", "column_width?": "", **DRAW_ON}),
        "hgl_set": ("Set hydraulic / energy grade lines and flow on a gravity network's pipes and structures (e.g. from a "
                    "SewerGEMS or StormCAD run) so profile views and labels can show them.",
                    {"network": "", "pipes?": "[{name, hgl_up?, hgl_down?, egl_up?, egl_down?, flow?}, ...]",
                     "structures?": "[{name, hgl?, egl?}, ...]"}),
        "labels_add": ("Add default labels to the pipes and structures of a gravity network.",
                       {"pipe_network": "", "pipes?": "default true", "structures?": "default true"}),
    },
    "Pressure networks": {
        "pressure_network_create": ("Create an empty pressure network.", {"name": "", "parts_list": "name or handle", **NETWORK_PROPS}),
        "pressure_network_set": ("Change a pressure network.", {"name": "", "new_name?": "", "parts_list?": "", **NETWORK_PROPS}),
        "pressure_network_erase": ("Erase a pressure network with all its parts.", {"name": ""}),
        "pressure_add": ("Add straight pipes, fittings and appurtenances to a pressure network (new or existing). Each part is "
                         "chosen from the parts list by 'size' (a whole number in its description, e.g. 150) and 'match' (words "
                         "in it, e.g. 'ductile'); exactly one part must match. Fittings/appurtenances connect to pipe ends at the "
                         "same point. z is the pipe centreline elevation.",
                         {"network": "", "pipes?": "[{id?, name?, description?, start:[x,y,z], end:[x,y,z], size, match? (or part: exact description), "
                                                    "through?: [x,y] makes a curved pipe through that point}, ...]",
                          "fittings?": "[{id?, name?, description?, at:[x,y,z], type?: Elbow|Tee|Reducer|Cross|Cap|..., size, match? (or part)}, ...]",
                          "source?": "with source_id on an item: the source model, stored on the part (get_source_tags)", "run?": "",
                          "appurtenances?": "[{id?, name?, description?, at:[x,y,z], type?: Valve|Hydrant|..., size, match? (or part)}, ...]",
                          "parts_list?": "default: the network's", "connect_tolerance?": "default 0.01"}),
        "pressure_pipe_run": ("Create a pipe run along a 2D path at a depth of cover below the network's reference surface, with "
                              "bends added automatically (the way the Civil 3D pipe-run command works).",
                              {"network": "", "name": "", "points": "[[x,y], ...]", "size": "", "match?": "", "cover?": "default 1.0",
                               "auto_bends?": "default true", "keep_path?": "keep the path polyline", "layer?": "", "parts_list?": ""}),
        "pressure_run_edit": ("Edit a pressure pipe run: add or remove bends at plan points (PIs) and vertical bends at [station, "
                              "elevation], make it follow a profile of its alignment at an offset, set the vertical offset type, "
                              "reset its reference profile, merge another run into it, or break it in two at a plan point. "
                              "Order: add, remove, follow / offset, reset, merge, break.",
                              {"network": "", "run": "", "bends?": "[[x,y]]", "vertical_bends?": "[[station, elevation]]",
                               "remove_bends?": "[[x,y]] PIs to remove", "remove_vertical_bends?": "[[station, elevation]]",
                               "follow_profile?": "profile name of the run's alignment", "offset?": "m, with follow_profile",
                               "offset_type?": "cut_length | offset_at_bends | offset_at_fitting", "keep_follow?": "default true",
                               "reset_reference_profile?": "true", "merge?": "other run name",
                               "break_at?": "[x,y] plan point", "new_run_name?": "name of the second run after break_at"}),
        "pressure_part_set": ("Move or resize ONE pressure part.",
                              {"handle": "", "start?": "[x,y,z] (pipe)", "end?": "[x,y,z] (pipe)", "location?": "[x,y,z] (fitting/appurtenance)",
                               "size?": "new size", "match?": "", "description?": ""}),
        "pressure_labels_add": ("Add plan labels to the pipes, fittings and appurtenances of a pressure network.",
                                {"pressure_network": "", "pipes?": "default true", "fittings?": "default true", "appurtenances?": "default true",
                                 "handles?": "label only these parts (default: every part of the chosen kinds)",
                                 "pipe_style?": "see list_styles kind pressure_pipe_label", "fitting_style?": "", "appurtenance_style?": ""}),
    },
}


def _flatten(groups: dict[str, Group]) -> Group:
    flat: Group = {}
    for group in groups.values():
        for name, entry in group.items():
            assert name not in flat, f"{name} is listed twice"
            flat[name] = entry
    return flat


READ_ACTIONS: Group = _flatten(READ_GROUPS)
EDIT_OPS: Group = _flatten(EDIT_GROUPS)

# --------------------------------------------------------------------------- parameter descriptions left empty above
#
# Since 0.28.2 the tool description is an index and help(topic) is the only place a client learns what a parameter
# takes, so no parameter may come back from help without at least its format. An entry above may still leave a
# description empty where the name says it all; it is then filled from
#   PARAM_NOTES             - written by hand, for parameters the generated table cannot classify;
#   param_kinds.PARAM_KINDS - generated by tools/gen_param_kinds.py from the accessor the plugin reads the parameter
#                             with: text, number, true or false, a point, the name of an existing alignment ...
# tests/resources_test.py fails when a parameter is left without a description.

_STYLE = "name of an existing {} (see list_styles)"
_QUERY = "text as on the Include / Exclude tabs of Civil 3D's Point Group Properties, e.g. {}"
_PRESSURE_NET = "name of an existing pressure network"
_SIZE_INDEX = "whole number: position of the size in the part family, from 0 (see list_gravity_parts)"
_MATCH = "words in the part's description, e.g. 'ductile'; exactly one part must match size and match"
PARAM_NOTES: dict[str, dict[str, str]] = {
    "curve_break": {"handle": "handle of a plain AutoCAD curve: line, arc, circle, polyline, spline or ellipse"},
    "curve_extend": {"handle": "handle of a plain AutoCAD curve: line, arc, circle, polyline, spline or ellipse"},
    "viewport_set": {"window": "[xmin, ymin, xmax, ymax] in model space", "scale": "\"1:500\" (paper mm to drawing units)"},
    "cogo_point_set": {"number": "the point's number: a positive whole number"},
    "point_group_create": {
        "include_numbers": _QUERY.format('"1-100,150"'), "exclude_numbers": _QUERY.format('"1-100,150"'),
        "include_raw_descriptions": _QUERY.format('"TREE*,MH"'), "exclude_raw_descriptions": _QUERY.format('"TREE*,MH"'),
        "include_full_descriptions": _QUERY.format('"TREE*,MH"'),
        "include_names": _QUERY.format('"BM*"'), "exclude_names": _QUERY.format('"BM*"'),
        "exclude_elevations": _QUERY.format('">100"')},
    "network_styles": {"pipe_style": _STYLE.format("pipe style"), "structure_style": _STYLE.format("structure style")},
    "pipe_curved_add": {"size_index": _SIZE_INDEX},
    "part_swap": {"size_index": _SIZE_INDEX},
    "pipe_break": {"size_index": _SIZE_INDEX},
    "alignment_labels_add": {"design_speed_style": _STYLE.format("design speed label style"),
                             "station_equation_style": _STYLE.format("station equation label style"),
                             "superelevation_style": _STYLE.format("superelevation critical point label style")},
    "section_labels_add": {
        "pipe_style": _STYLE.format("pipe section label style"), "structure_style": _STYLE.format("structure label style"),
        "pressure_pipe_style": _STYLE.format("pressure pipe section label style"),
        "fitting_style": _STYLE.format("pressure fitting label style"),
        "appurtenance_style": _STYLE.format("pressure appurtenance label style"),
        "major_offset_style": _STYLE.format("section major offset label style"),
        "minor_offset_style": _STYLE.format("section minor offset label style"),
        "grade_break_style": _STYLE.format("section grade break label style"),
        "segment_style": _STYLE.format("section segment label style"),
        "corridor_point_style": _STYLE.format("section corridor point label style")},
    "pressure_network_set": {"name": _PRESSURE_NET},
    "pressure_network_erase": {"name": _PRESSURE_NET},
    "pressure_add": {"network": _PRESSURE_NET},
    "pressure_pipe_run": {"network": _PRESSURE_NET, "match": _MATCH,
                          "size": "a whole number in the part's description, e.g. 150 (see list_pressure_part_sizes)"},
    "pressure_part_set": {"match": _MATCH},
    "pressure_labels_add": {"fitting_style": _STYLE.format("pressure fitting label style"),
                            "appurtenance_style": _STYLE.format("pressure appurtenance label style")},
    "sewergems_check": {"outfalls_csv": "outfall FlexTable CSV"},
    "sewergems_import": {"outfalls_csv": "outfall FlexTable CSV"},
    "model_compare": {"outfalls_csv": "outfall FlexTable CSV", "conduits_csv": "conduit FlexTable CSV"},
    "band_table_refresh": {"dry_run": "true: report what would be redrawn and change nothing"},
}


def _describe_empty_params() -> None:
    try:
        from param_kinds import PARAM_KINDS
    except ImportError:                      # the generated table is absent: help still works, with the gaps
        PARAM_KINDS = {}
    for entries in (READ_ACTIONS, LOCAL_ACTIONS, EDIT_OPS):
        for name, (_, params) in entries.items():
            for key, text in params.items():
                if str(text).strip():
                    continue
                plain = key.rstrip("?")
                filled = PARAM_NOTES.get(name, {}).get(plain) or PARAM_KINDS.get(name, {}).get(plain, "")
                if not key.endswith("?"):    # a required parameter has no default
                    filled = filled.replace(" (default: the current layer)", "").replace(
                        " (default: 'Standard', else the first; see list_styles)", " (see list_styles)")
                params[key] = filled


_describe_empty_params()


# --------------------------------------------------------------------------- parameter names a request may carry
#
# The server refuses a parameter name it does not know (audit 0.28 M-1): a misspelt optional parameter ("colour" for
# "color") used to be dropped without a word, and the operation reported success without it. A name is known when the
# catalogue entry lists it or when it is in UNADVERTISED_PARAMS: names the plugin reads but the catalogue does not
# advertise (the source tags the imports put on what they draw, a few legacy or internal options).
# tests/params_test.py derives the same sets from the plugin sources and fails when the two disagree.

_TAGS = {"source", "source_id", "run"}     # provenance tags (see source_tag_set), accepted where the plugin reads them
_TAGGED = ("draw_arc", "draw_block", "draw_circle", "draw_dimension", "draw_ellipse", "draw_field_text", "draw_hatch",
           "draw_leader", "draw_line", "draw_mline", "draw_mtext", "draw_point", "draw_polyline", "draw_solid", "draw_spline",
           "draw_table", "draw_text", "draw_wipeout", "draw_xline", "network_table", "sheet_index_table", "title_block_insert",
           "underlay_attach", "viewport_create", "xref_attach")
UNADVERTISED_PARAMS: dict[str, set[str]] = {op: set(_TAGS) for op in _TAGGED}
for _name, _extra in {
    "alignment_connected_create": {"spiral_type"},
    "block_define": {"layer"},
    "block_import": {"block"},
    "diagnose_save": {"filer"},
    "feature_line_edit": {"name"},
    "get_feature_line": {"name"},
    "network_interference": {"clearance"},      # the earlier name of 'within'
    "pressure_part_set": {"family", "inner_diameter", "parts_list", "size_index"},
    "pressure_pipe_run": {"family", "inner_diameter", "size_index"},
    "sheet_index_table": {"color", "in_block"},
    "title_block_insert": {"as_block", "blocks", "color", "in_block"},
    "viewport_create": {"color", "thaw_layers", "in_block"},   # in_block is refused there (a viewport needs a layout)
    "xref_attach": {"color", "in_block"},
    "xref_clip": {"inverted"},          # read only to refuse it with the reason
    "xref_detach": {"insert"},
    "xref_reload": {"insert"},
}.items():
    UNADVERTISED_PARAMS.setdefault(_name, set()).update(_extra)

EDIT_ACTION_PARAMS = frozenset({"operations", "target", "request_id", "dry_run", "workflow"})


def accepted_params(name: str) -> frozenset[str]:
    """Every parameter name a read action or an edit operation may carry (without the '?' of optional ones)."""
    if name in EDIT_OPS:
        listed = EDIT_OPS[name][1]
    elif name in READ_ACTIONS:
        listed = {**READ_ACTIONS[name][1], "target": ""}
    else:
        listed = LOCAL_ACTIONS[name][1]
    return frozenset(key.rstrip("?") for key in listed) | frozenset(UNADVERTISED_PARAMS.get(name, ()))


def unknown_params(what: str, given, accepted) -> str | None:
    """The refusal for parameter names that are not accepted, with the nearest accepted name for each; None when all are."""
    import difflib
    unknown = sorted(str(key) for key in given if key not in accepted)
    if not unknown:
        return None
    parts = []
    for key in unknown:
        near = difflib.get_close_matches(key, sorted(accepted), n=1, cutoff=0.6)
        parts.append(f"'{key}'" + (f" (did you mean '{near[0]}'?)" if near else ""))
    return (f"{what}: unknown parameter{'s' if len(unknown) > 1 else ''} {', '.join(parts)}. "
            f"It accepts: {', '.join(sorted(accepted)) or 'no parameters'}.")


# --------------------------------------------------------------------------- rendering

EDIT_PARAMS = {"operations": "list of edit operations", "target": "drawing target from get_drawing_info",
               "request_id": "unique edit UUID", "dry_run?": "bool"}


def detail() -> str:
    """How much the tool description carries (roadmap #80). The description is sent with every message, so the default
    is an index; what an entry does and what its parameters mean come from help(topic) or civil3d://help/{topic}:
    'index'    (default since 0.28.2): each entry's name and its required parameters, '...' where it has optional ones;
    'standard' (C3D_MCP_STANDARD=1): the index plus the start of each summary (the default of 0.26 - 0.28.1, 3 times larger);
    'compact'  (C3D_MCP_COMPACT=1): names only;
    'full'     (C3D_MCP_FULL=1): every summary and parameter description, as up to 0.25."""
    import os
    def on(name: str) -> bool:
        return os.environ.get(name, "").strip().lower() in ("1", "true", "yes")
    if on("C3D_MCP_COMPACT"):
        return "compact"
    if on("C3D_MCP_FULL"):
        return "full"
    if on("C3D_MCP_STANDARD"):
        return "standard"
    return "index"


def compact() -> bool:
    return detail() == "compact"


def _first_sentence(summary: str, limit: int = 90) -> str:
    text = summary.split(". ")[0].rstrip(".")
    return text if len(text) <= limit else text[:limit - 1].rstrip() + "…"


def _short_params(params: dict) -> list[str]:
    """Index and standard: the required parameters, then a count of the optional ones (help(topic) lists them)."""
    required = [p for p in params if not p.endswith("?")]
    optional = len(params) - len(required)
    return required + ([f"+{optional} optional"] if optional else [])


def _signatures(groups: dict[str, Group]) -> list[str]:
    """One heading per group, one line per entry: '- name(param, +N optional)' (index), the same with the start of the
    summary (standard), or '- name(param, param?): summary' (full)."""
    out: list[str] = []
    level = detail()
    for title, group in groups.items():
        out.append(f"[{title}]")
        if level == "compact":
            # One line per group: the names only. help(topic) gives the summary and parameters.
            out.append(", ".join(group))
            continue
        for name, (summary, params) in group.items():
            if level == "index":
                # required parameters; '...' when there are optional ones too (their count is not worth 3 KB a message)
                required = [p for p in params if not p.endswith("?")]
                names = required + (["..."] if len(required) < len(params) else [])
            else:
                names = list(params) if level == "full" else _short_params(params)
            entry = f"- {name}({', '.join(names)})" if names else f"- {name}"
            if level != "index":
                entry += ": " + (summary if level == "full" else _first_sentence(summary))
            out.append(entry)
    return out


def _help_hint() -> str:
    level = detail()
    if level == "compact":
        return (" Only names are listed here (compact mode): call help with topic=<action or operation name> (several: "
                "comma-separated) for its summary and parameters before using it.")
    if level == "standard":
        return (" Here each entry shows its required parameters, how many optional ones it has, and the start of its summary: "
                "before using an action or operation for the first time, call help with topic=<name> (several: comma-separated) "
                "for the full summary and every parameter (also readable as the MCP resource civil3d://help/<name>).")
    if level == "index":
        return (" The lists below are an index: each entry's name and its required parameters; '...' means it also takes "
                "optional ones, an entry without parentheses takes none. What an entry does and what its parameters mean "
                "are NOT listed here. Before the first use of an action or edit operation in a conversation, call help with "
                "topic=<name> (several: comma-separated): it returns the full summary and every parameter with its "
                "description (also readable as the MCP resource civil3d://help/<name>). To choose between the entries of a "
                "group, call help with topic=<[group title]>: it returns what each one does. Do not guess a parameter's "
                "name or format: unknown parameters are refused.")
    return ""


def tool_description(mode: str = "all") -> str:
    """Description advertised to MCP clients. Mode is 'all', 'read', 'edit' or 'import' (split mode's import tool)."""
    out: list[str] = []
    if mode == "import":
        out.append("Import a Bentley SewerGEMS / WaterGEMS model, or make plan and profile sheets, in the drawing open in "
                   "Civil 3D (it draws, so it needs edit permission). Call with action=<name> and params={...}; run the matching "
                   "*_check / pp_sheets_plan action of the read tool first, and pass target and request_id from get_drawing_info.")
        if detail() != "full":
            out.append("Entries show their required parameters ('...' or a count: optional ones too): civil3d_read help "
                       "with topic=<name> gives what the entry does and every parameter; call it before the first use.")
        out += _signatures({"Imports": {k: v for k, v in LOCAL_ACTIONS.items() if k in IMPORT_ACTIONS}})
        return "\n".join(out)
    if mode in ("all", "read"):
        out.append("Work with the drawing open in Autodesk Civil 3D on this computer. Call with action=<name> and params={...}. "
                   "Reading never changes the drawing (show_objects changes only the view and selection). Parameters ending in ? are optional. action='help' returns every "
                   "parameter description." + _help_hint())
        out.append("\nREAD ACTIONS")
        out += _signatures(READ_GROUPS)
        local = LOCAL_ACTIONS if mode == "all" else {k: v for k, v in LOCAL_ACTIONS.items() if k not in IMPORT_ACTIONS}
        out += _signatures({"QA / help": local})
    if mode in ("all", "edit"):
        out.append("\nEDIT ACTION\n- edit(operations, target, request_id, dry_run?): " + EDIT_ACTION)
        shown = ("required parameters, a count of optional ones and the start of each summary" if detail() == "standard"
                 else "names only" if detail() == "compact" else "required parameters, '...' where there are optional ones")
        out.append("\nEDIT OPERATIONS (each is {op: name, ...})" + (
            "" if detail() == "full" or mode == "all" else
            f" - {shown}: civil3d_read help with topic=<op name> (several: comma-separated) gives the full entry, "
            "topic=<[group title]> what each operation of a group does; call it before using an operation for the first time."))
        out += _signatures(EDIT_GROUPS)
        out.append("\nCoordinates are drawing units (easting, northing, elevation). Objects are addressed by name, parts and "
                   "plain entities by the 'handle' the read actions return. Before a large edit, read the relevant lists, "
                   "then send ONE batch.")
    return "\n".join(out)


def help_data(topic: str | None = None, *, include_edits: bool = True) -> dict:
    def full(entries: Group) -> dict:
        return {name: {"summary": summary, "params": params} for name, (summary, params) in entries.items()}

    local = LOCAL_ACTIONS if include_edits else {k: v for k, v in LOCAL_ACTIONS.items() if k not in IMPORT_ACTIONS}
    entries = ((READ_ACTIONS, "action"), (local, "action"))
    edit = {"summary": EDIT_ACTION, "params": EDIT_PARAMS}
    if topic is None:
        data = {"readActions": full(READ_ACTIONS), "localActions": full(local)}
        if include_edits:
            data.update(edit=edit, editOperations=full(EDIT_OPS))
        return data
    if "," in topic:   # several topics in one call
        parts = [x.strip() for x in topic.split(",") if x.strip()][:40]
        if parts:
            merged: dict = {}
            for t in parts:
                merged.update(help_data(t, include_edits=include_edits))
            return merged
    clean = topic.strip()
    title = clean.strip("[]").strip().casefold()
    if title and clean not in READ_ACTIONS and clean not in EDIT_OPS and clean not in LOCAL_ACTIONS:
        # A group title as printed in the tool description: what each entry of the group does (the index has no
        # summaries). Read and edit groups can share a title; parameters come from help with the names.
        found: dict = {}
        sections = [("readActions", READ_GROUPS), ("localActions", {"QA / help": local})]
        if include_edits:
            sections.append(("editOperations", EDIT_GROUPS))
        for key, groups in sections:
            for name, group in groups.items():
                if name.casefold() == title:
                    found[key] = {entry: summary for entry, (summary, _) in group.items()}
        if found:
            return {f"[{clean.strip('[]').strip()}]": {
                **found, "next": "help with topic=<name> (several: comma-separated) gives every parameter of an entry."}}
    if include_edits and clean == "edit":
        return {"edit": {**edit, "operations": full(EDIT_OPS)}}
    if include_edits:
        entries += ((EDIT_OPS, "edit operation (use inside action 'edit')"),)
    for group, kind in entries:
        if clean in group:
            summary, params = group[clean]
            return {clean: {"summary": summary, "params": params, "kind": kind}}
    groups = sorted({*READ_GROUPS, "QA / help", *(EDIT_GROUPS if include_edits else ())})
    raise ValueError(f"Unknown help topic '{topic}'. Pass an action or edit operation name, or one of the group titles: "
                     + ", ".join(f"[{g}]" for g in groups) + ".")
