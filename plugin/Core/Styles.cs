using System.Text.RegularExpressions;
namespace C3dMcpBridge;

/// <summary>Civil 3D styles: the collections an edit may take a style name from, and resolving a name to a style.</summary>
internal static class Styles
{
    private static CivilStyles.LabelStylesRoot Labels(CivilDoc civ) => civ.Styles.LabelStyles;

    /// <summary>list_styles 'kind' -> the collection. The single list of supported kinds.</summary>
    private static readonly Dictionary<string, Func<CivilDoc, CivilStyles.StyleCollectionBase>> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["alignment"] = civ => civ.Styles.AlignmentStyles,
        ["alignment_label_set"] = civ => civ.Styles.LabelSetStyles.AlignmentLabelSetStyles,
        ["profile"] = civ => civ.Styles.ProfileStyles,
        ["profile_label_set"] = civ => civ.Styles.LabelSetStyles.ProfileLabelSetStyles,
        ["profile_view"] = civ => civ.Styles.ProfileViewStyles,
        ["section_view"] = civ => civ.Styles.SectionViewStyles,
        ["marker"] = civ => civ.Styles.MarkerStyles,
        ["code_set"] = civ => civ.Styles.CodeSetStyles,
        ["profile_view_band_set"] = civ => civ.Styles.ProfileViewBandSetStyles,
        ["surface"] = civ => civ.Styles.SurfaceStyles,
        ["parcel"] = civ => civ.Styles.ParcelStyles,
        ["corridor"] = civ => civ.Styles.CorridorStyles,
        ["pipe"] = civ => civ.Styles.PipeStyles,
        ["structure"] = civ => civ.Styles.StructureStyles,
        ["point"] = civ => civ.Styles.PointStyles,
        ["point_label"] = civ => Labels(civ).PointLabelStyles.LabelStyles,
        ["feature_line"] = civ => civ.Styles.FeatureLineStyles,
        ["sample_line"] = civ => civ.Styles.SampleLineStyles,
        ["pressure_pipe_label"] = PressurePipeLabels,
        ["pressure_fitting_label"] = PressureFittingLabels,
        ["pressure_appurtenance_label"] = PressureAppurtenanceLabels,
        ["gravity_parts_list"] = civ => civ.Styles.PartsListSet,
        ["pipe_label"] = civ => Labels(civ).PipeLabelStyles.PlanProfileLabelStyles,
        ["structure_label"] = civ => Labels(civ).StructureLabelStyles.LabelStyles,
        ["band_profile_data"] = civ => civ.Styles.BandStyles.ProfileViewProfileDataBandStyles,
        ["band_pipe_network"] = civ => civ.Styles.BandStyles.ProfileViewPipeNetworkBandStyles,
        ["band_horizontal_geometry"] = civ => civ.Styles.BandStyles.ProfileViewHorizontalGeometryBandStyles,
        ["band_vertical_geometry"] = civ => civ.Styles.BandStyles.ProfileViewVerticalGeometryBandStyles,
        ["assembly"] = civ => civ.Styles.AssemblyStyles,
        // alignment label styles (the styles inside an alignment label set)
        ["alignment_major_station_label"] = civ => AlignmentLabels(civ).MajorStationLabelStyles,
        ["alignment_minor_station_label"] = civ => AlignmentLabels(civ).MinorStationLabelStyles,
        ["alignment_geometry_point_label"] = civ => AlignmentLabels(civ).GeometryPointLabelStyles,
        ["alignment_station_equation_label"] = civ => AlignmentLabels(civ).StationEquationLabelStyles,
        ["alignment_design_speed_label"] = civ => AlignmentLabels(civ).DesignSpeedLabelStyles,
        ["alignment_superelevation_label"] = civ => AlignmentLabels(civ).SuperelevationCriticalPointsLabelStyles,
        ["alignment_cant_label"] = civ => AlignmentLabels(civ).CantCriticalPointsLabelStyles,
        ["alignment_station_offset_label"] = civ => AlignmentLabels(civ).StationOffsetLabelStyles,
        ["alignment_line_label"] = civ => AlignmentLabels(civ).LineLabelStyles,
        ["alignment_curve_label"] = civ => AlignmentLabels(civ).CurveLabelStyles,
        ["alignment_spiral_label"] = civ => AlignmentLabels(civ).SpiralLabelStyles,
        ["alignment_tangent_intersection_label"] = civ => AlignmentLabels(civ).TangentIntersectionLabelStyles,
        ["alignment_pi_label"] = civ => AlignmentLabels(civ).PointOfIntersectionLabelStyles,
        ["alignment_vertical_geometry_point_label"] = civ => AlignmentLabels(civ).VerticalGeometryPointLabelStyles,
        // ---- added after the road-department drawings (every remaining style collection of the API)
        // object and view styles
        ["section"] = civ => civ.Styles.SectionStyles,
        ["section_view_band_set"] = civ => civ.Styles.SectionViewBandSetStyles,
        ["superelevation_view"] = civ => civ.Styles.SuperelevationViewStyles,
        ["cant_view"] = civ => civ.Styles.CantViewStyles,
        ["mass_haul_view"] = civ => civ.Styles.MassHaulViewStyles,
        ["mass_haul_line"] = civ => civ.Styles.MassHaulLineStyles,
        ["link"] = civ => civ.Styles.LinkStyles,
        ["shape"] = civ => civ.Styles.ShapeStyles,
        ["catchment"] = civ => civ.Styles.CatchmentStyles,
        ["intersection"] = civ => civ.Styles.IntersectionStyles,
        ["interference"] = civ => civ.Styles.InterferenceStyles,
        ["match_line"] = civ => civ.Styles.MatchLineStyles,
        ["view_frame"] = civ => civ.Styles.ViewFrameStyles,
        ["sheet"] = civ => civ.Styles.SheetStyles,
        ["slope_pattern"] = civ => civ.Styles.SlopePatternStyles,
        ["projection"] = civ => civ.Styles.ProjectionStyles,
        ["grading"] = civ => civ.Styles.GradingStyles,
        ["building_site"] = civ => civ.Styles.BuildingSiteStyles,
        ["survey_figure"] = civ => civ.Styles.SurveyFigureStyles,
        ["section_label_set"] = civ => civ.Styles.LabelSetStyles.SectionLabelSetStyles,
        // band styles
        ["band_sectional_data"] = civ => civ.Styles.BandStyles.ProfileViewSectionalDataBandStyles,
        ["band_superelevation"] = civ => civ.Styles.BandStyles.ProfileViewSuperElevationBandStyles,
        ["band_section_data"] = civ => civ.Styles.BandStyles.SectionViewSectionDataBandStyles,
        ["band_section_segments"] = civ => civ.Styles.BandStyles.SectionViewSegmentsBandStyles,
        // general labels (note, line, curve) and the labels of assembly codes (link, marker, shape: used by code set styles)
        ["general_note_label"] = civ => Labels(civ).GeneralNoteLabelStyles,
        ["general_line_label"] = civ => Labels(civ).GeneralLineLabelStyles,
        ["general_curve_label"] = civ => Labels(civ).GeneralCurveLabelStyles,
        ["link_label"] = civ => Labels(civ).GeneralLinkLabelStyles,
        ["marker_label"] = civ => Labels(civ).GeneralMarkerLabelStyles,
        ["shape_label"] = civ => Labels(civ).GeneralShapeLabelStyles,
        // profile label styles (the styles inside a profile label set)
        ["profile_major_station_label"] = civ => ProfileLabels(civ).MajorStationLabelStyles,
        ["profile_minor_station_label"] = civ => ProfileLabels(civ).MinorStationLabelStyles,
        ["profile_horizontal_geometry_point_label"] = civ => ProfileLabels(civ).HorizontalGeometryPointLabelStyles,
        ["profile_grade_break_label"] = civ => ProfileLabels(civ).GradeBreakLabelStyles,
        ["profile_line_label"] = civ => ProfileLabels(civ).LineLabelStyles,
        ["profile_curve_label"] = civ => ProfileLabels(civ).CurveLabelStyles,
        // profile view and section view labels
        ["profile_view_depth_label"] = civ => Labels(civ).ProfileViewLabelStyles.DepthLabelStyles,
        ["profile_view_station_elevation_label"] = civ => Labels(civ).ProfileViewLabelStyles.StationElevationLabelStyles,
        ["section_view_grade_label"] = civ => Labels(civ).SectionViewLabelStyles.GradeLabelStyles,
        ["section_view_offset_elevation_label"] = civ => Labels(civ).SectionViewLabelStyles.OffsetElevationLabelStyles,
        ["projection_profile_view_label"] = civ => Labels(civ).ProjectionLabelStyles.ProfileViewProjectionLabelStyles,
        ["projection_section_view_label"] = civ => Labels(civ).ProjectionLabelStyles.SectionViewProjectionLabelStyles,
        // section labels (the styles inside a section label set) and sample lines
        ["section_major_offset_label"] = civ => Labels(civ).SectionLabelStyles.MajorOffsetLabelStyles,
        ["section_minor_offset_label"] = civ => Labels(civ).SectionLabelStyles.MinorOffsetLabelStyles,
        ["section_grade_break_label"] = civ => Labels(civ).SectionLabelStyles.GradeBreakLabelStyles,
        ["section_segment_label"] = civ => Labels(civ).SectionLabelStyles.SegmentLabelStyles,
        ["section_corridor_point_label"] = civ => Labels(civ).SectionLabelStyles.CorridorPointLabelStyles,
        ["sample_line_label"] = civ => Labels(civ).SampleLineLabelStyles.LabelStyles,
        // surface, parcel, pipe (crossing), catchment, intersection, plan production labels
        ["surface_contour_label"] = civ => Labels(civ).SurfaceLabelStyles.ContourLabelStyles,
        ["surface_slope_label"] = civ => Labels(civ).SurfaceLabelStyles.SlopeLabelStyles,
        ["surface_spot_elevation_label"] = civ => Labels(civ).SurfaceLabelStyles.SpotElevationLabelStyles,
        ["surface_watershed_label"] = civ => Labels(civ).SurfaceLabelStyles.WatershedLabelStyles,
        ["parcel_area_label"] = civ => Labels(civ).ParcelLabelStyles.AreaLabelStyles,
        ["parcel_line_label"] = civ => Labels(civ).ParcelLabelStyles.LineLabelStyles,
        ["parcel_curve_label"] = civ => Labels(civ).ParcelLabelStyles.CurveLabelStyles,
        ["pipe_crossing_profile_label"] = civ => Labels(civ).PipeLabelStyles.CrossProfileLabelStyles,
        ["pipe_section_label"] = civ => Labels(civ).PipeLabelStyles.CrossSectionLabelStyles,
        ["catchment_area_label"] = civ => Labels(civ).CatchmentLabelStyles.AreaLabelStyles,
        ["catchment_flow_segment_label"] = civ => Labels(civ).CatchmentLabelStyles.FlowSegmentLabelStyles,
        ["intersection_location_label"] = civ => Labels(civ).IntersectionLabelStyles.LocationLabelStyles,
        ["view_frame_label"] = civ => Labels(civ).ViewFrameLabelStyles.LabelStyles,
        ["match_line_left_label"] = civ => Labels(civ).MatchLineLabelStyles.LeftLabelStyles,
        ["match_line_right_label"] = civ => Labels(civ).MatchLineLabelStyles.RightLabelStyles,
        // Civil 3D table styles
        ["table_alignment_line"] = civ => civ.Styles.TableStyles.AlignmentLineTableStyles,
        ["table_alignment_curve"] = civ => civ.Styles.TableStyles.AlignmentCurveTableStyles,
        ["table_alignment_spiral"] = civ => civ.Styles.TableStyles.AlignmentSpiralTableStyles,
        ["table_alignment_segment"] = civ => civ.Styles.TableStyles.AlignmentSegmentTableStyles,
        ["table_pipe"] = civ => civ.Styles.TableStyles.PipeTableStyles,
        ["table_structure"] = civ => civ.Styles.TableStyles.StructureTableStyles,
        ["table_point"] = civ => civ.Styles.TableStyles.PointTableStyles,
        ["table_parcel_area"] = civ => civ.Styles.TableStyles.ParcelAreaTableStyles,
        ["table_parcel_line"] = civ => civ.Styles.TableStyles.ParcelLineTableStyles,
        ["table_parcel_curve"] = civ => civ.Styles.TableStyles.ParcelCurveTableStyles,
        ["table_parcel_segment"] = civ => civ.Styles.TableStyles.ParcelSegmentTableStyles,
        ["table_section_view_material"] = civ => civ.Styles.TableStyles.SectionViewMaterialTableStyles,
        ["table_section_view_total_volume"] = civ => civ.Styles.TableStyles.SectionViewTotalVolumeTableStyles,
        ["table_quantity_takeoff_material"] = civ => civ.Styles.TableStyles.QuantityTakeoffMaterialTableStyles,
        ["table_quantity_takeoff_total_volume"] = civ => civ.Styles.TableStyles.QuantityTakeoffTotalVolumeTableStyles,
        ["table_surface_elevation"] = civ => civ.Styles.TableStyles.SurfaceElevationTableStyles,
        ["table_surface_slope"] = civ => civ.Styles.TableStyles.SurfaceSlopeTableStyles,
        ["table_surface_contour"] = civ => civ.Styles.TableStyles.SurfaceContourTableStyles,
        ["table_surface_direction"] = civ => civ.Styles.TableStyles.SurfaceDirectionTableStyles,
        ["table_surface_watershed"] = civ => civ.Styles.TableStyles.SurfaceWatershedTableStyles,
        ["table_surface_user_contour"] = civ => civ.Styles.TableStyles.SurfaceUserDefinedContourTableStyles,
        ["table_surface_slope_arrow"] = civ => civ.Styles.TableStyles.SurfaceSlopeArrowContourTableStyles,
    };

    private static CivilStyles.LabelStylesAlignmentRoot AlignmentLabels(CivilDoc civ) => Labels(civ).AlignmentLabelStyles;

    private static CivilStyles.LabelStylesProfileRoot ProfileLabels(CivilDoc civ) => Labels(civ).ProfileLabelStyles;

    public static CivilStyles.StyleCollectionBase PressurePipeLabels(CivilDoc civ) =>
        CivilStyles.LabelStylesRootPressurePipesExtension.GetPressurePipeLabelStyles(Labels(civ)).PlanProfileLabelStyles;

    public static CivilStyles.StyleCollectionBase PressureFittingLabels(CivilDoc civ) =>
        CivilStyles.LabelStylesRootPressurePipesExtension.GetPressureFittingLabelStyles(Labels(civ)).LabelStyles;

    public static CivilStyles.StyleCollectionBase PressureAppurtenanceLabels(CivilDoc civ) =>
        CivilStyles.LabelStylesRootPressurePipesExtension.GetPressureAppurtenanceLabelStyles(Labels(civ)).LabelStyles;

    public static IEnumerable<string> KindNames => Kinds.Keys;

    /// <summary>The band type that goes with a band style kind (band_profile_data -> ProfileData).</summary>
    public static Autodesk.Civil.BandType? BandTypeOf(string kind) => kind.ToLowerInvariant() switch
    {
        "band_profile_data" => Autodesk.Civil.BandType.ProfileData,
        "band_pipe_network" => Autodesk.Civil.BandType.PipeNetwork,
        "band_horizontal_geometry" => Autodesk.Civil.BandType.HorizontalGeometry,
        "band_vertical_geometry" => Autodesk.Civil.BandType.VerticalGeometry,
        "band_sectional_data" => Autodesk.Civil.BandType.SectionalData,
        "band_superelevation" => Autodesk.Civil.BandType.SuperelevationData,
        "band_section_data" => Autodesk.Civil.BandType.SectionData,
        "band_section_segments" => Autodesk.Civil.BandType.SectionSegment,
        _ => null,
    };

    public static CivilStyles.StyleCollectionBase Collection(CivilDoc civ, string kind) =>
        Kinds.TryGetValue(kind, out var get)
            ? get(civ)
            : throw new ArgumentException($"kind must be one of: {string.Join(", ", Kinds.Keys)}.");

    /// <summary>
    /// The name of a style or parts list. StyleBase re-declares Name as set-only; the getter is on its base class,
    /// Autodesk.Civil.DatabaseServices.DBObject. Returns null when the object has no readable name.
    /// </summary>
    public static string? NameOf(DBObject style)
    {
        try { return style is CivilDb.DBObject named && named.Name is { Length: > 0 } name ? name : null; }
        catch { return null; }
    }

    /// <summary>The style Civil 3D templates use as their general-purpose default.</summary>
    internal const string StandardStyle = "Standard";

    /// <summary>A style by name. Without a name: the style called "Standard" when there is one, otherwise the first.</summary>
    public static ObjectId Id(CivilStyles.StyleCollectionBase styles, string? name, string what)
    {
        if (!string.IsNullOrEmpty(name))
        {
            try { return styles[name]; }
            catch { throw new ArgumentException($"{what} '{name}' not found in this drawing. Use list_styles."); }
        }
        if (styles.Count == 0) throw new InvalidOperationException($"This drawing has no {what}; the template is missing it.");
        try { return styles[StandardStyle]; }
        catch { }
        // No 'Standard': the first style that shows something ("_No Labels" / "No Display" would draw nothing).
        for (int i = 0; i < styles.Count; i++)
        {
            string? n = null;
            try { n = (styles[i].GetObject(OpenMode.ForRead) as CivilStyles.StyleBase)?.Name; } catch { }
            if (n != null && !Regex.IsMatch(n, @"(^|[^a-z])no\s*(labels?|display)\b", RegexOptions.IgnoreCase)) return styles[i];
        }
        return styles[0];
    }

    /// <summary>The name of a label style component (text, arrow, ...); null when it cannot be read.</summary>
    public static string? ComponentName(DBObject component)
    {
        try
        {
            var general = component.GetType().GetProperty("General")?.GetValue(component);
            return general?.GetType().GetProperty("Name")?.GetValue(general) as string;
        }
        catch { return null; }
    }

    /// <summary>The name of the style behind an id (for replies).</summary>
    public static string? NameOf(Transaction tr, ObjectId styleId) => NameOf(tr.GetObject(styleId, OpenMode.ForRead));
}
