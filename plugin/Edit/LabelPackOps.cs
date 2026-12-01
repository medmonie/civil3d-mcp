namespace C3dMcpBridge;

/// <summary>
/// More labels for sheets (roadmap #74): alignment station and geometry point label sets, profile line (grade) labels,
/// spanning pipe labels in plan and profile, profile view depth labels, crossing pressure pipe labels in a profile view.
/// Without a style name the drawing's 'Standard' (or first) style of that kind is used.
/// </summary>
internal static class LabelPackOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["alignment_labels_add"] = AlignmentLabels;
        ops["profile_grade_labels_add"] = ProfileGradeLabels;
        ops["spanning_pipe_label_add"] = SpanningPipeLabel;
        ops["profile_view_depth_label_add"] = DepthLabel;
        ops["crossing_pressure_labels_add"] = CrossingPressureLabels;
        ops["profile_labels_add"] = ProfileLabels;
        ops["crossing_pipe_labels_add"] = CrossingPipeLabels;
        ops["catchment_labels_add"] = CatchmentLabels;
        ops["segment_labels_add"] = SegmentLabels;
    }

    private static CivilStyles.LabelStylesRoot L(EditContext c) => c.Civ.Styles.LabelStyles;

    private static object AlignmentLabels(EditContext c, JsonElement p)
    {
        var a = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"));
        var made = new List<object>();
        if (PositiveParam(p, "major_interval") is double major)
        {
            var style = Styles.Id(L(c).AlignmentLabelStyles.MajorStationLabelStyles, StrParam(p, "major_style"), "major station label style");
            var gid = CivilDb.AlignmentStationLabelGroup.CreateMajor(style, a.ObjectId, major);
            made.Add(new { kind = "major stations", interval = major, style = Styles.NameOf(c.Tr, style), handle = H(gid) });
            if (PositiveParam(p, "minor_interval") is double minor)
            {
                if (minor >= major) throw new ArgumentException("alignment_labels_add: minor_interval must be smaller than major_interval.");
                var ms = Styles.Id(L(c).AlignmentLabelStyles.MinorStationLabelStyles, StrParam(p, "minor_style"), "minor station label style");
                var mid = CivilDb.AlignmentMinorStationLabelGroup.Create(ms, gid, minor);
                made.Add(new { kind = "minor stations", interval = minor, style = Styles.NameOf(c.Tr, ms), handle = H(mid) });
            }
        }
        else if (Has(p, "minor_interval")) throw new ArgumentException("alignment_labels_add: minor_interval needs major_interval.");
        if (BoolParam(p, "geometry_points") ?? false)
        {
            var gs = Styles.Id(L(c).AlignmentLabelStyles.GeometryPointLabelStyles, StrParam(p, "geometry_style"), "geometry point label style");
            var gid = CivilDb.AlignmentGeometryPointLabelGroup.Create(gs, a.ObjectId);
            made.Add(new { kind = "geometry points", style = Styles.NameOf(c.Tr, gs), handle = H(gid) });
        }
        var ar = L(c).AlignmentLabelStyles;
        void Group(string flag, string kind, CivilStyles.StyleCollectionBase styles, string styleKey, Func<ObjectId, ObjectId, ObjectId> create)
        {
            if (!(BoolParam(p, flag) ?? false)) return;
            var st = Styles.Id(styles, StrParam(p, styleKey), kind + " label style");
            try { made.Add(new { kind, style = Styles.NameOf(c.Tr, st), handle = H(create(st, a.ObjectId)) }); }
            catch (Exception ex) { c.Warn($"alignment_labels_add: {kind}: {ex.Message}"); }
        }
        Group("design_speeds", "design speeds", ar.DesignSpeedLabelStyles, "design_speed_style", CivilDb.AlignmentDesignSpeedLabelGroup.Create);
        Group("station_equations", "station equations", ar.StationEquationLabelStyles, "station_equation_style", CivilDb.AlignmentStationEquationLabelGroup.Create);
        Group("superelevation", "superelevation critical points", ar.SuperelevationCriticalPointsLabelStyles, "superelevation_style",
              CivilDb.AlignmentSuperelevationLabelGroup.Create);
        if (BoolParam(p, "pis") ?? false) made.Add(PiLabels(c, a, p));
        if (made.Count == 0) throw new ArgumentException("alignment_labels_add: give major_interval (and minor_interval), geometry_points, pis, design_speeds, " +
                                                         "station_equations and / or superelevation (true); a requested group that Civil 3D refused is in the warnings.");
        return new { alignment = a.Name, labelGroups = made };
    }

    private static object ProfileGradeLabels(EditContext c, JsonElement p)
    {
        var pv = FindProfileView(c.Civ, c.Tr, NeedStr(p, "profile_view"));
        var a = (CivilDb.Alignment)c.Tr.GetObject(pv.AlignmentId, OpenMode.ForRead);
        var pr = FindProfile(c.Tr, a, NeedStr(p, "profile"));
        var style = Styles.Id(L(c).ProfileLabelStyles.LineLabelStyles, StrParam(p, "style"), "profile line label style");
        var gid = CivilDb.ProfileLineLabelGroup.Create(pv.ObjectId, pr.ObjectId, style);
        return new { profileView = pv.Name, profile = pr.Name, style = Styles.NameOf(c.Tr, style), handle = H(gid) };
    }

    private static object SpanningPipeLabel(EditContext c, JsonElement p)
    {
        string? network = StrParam(p, "network");
        var ids = new List<ObjectId>();
        foreach (var e in ArrParam(p, "pipes", 500))
            ids.Add(NetworkEditOps.PartId(c.Tr, c.Db, c.Civ, e.GetString() ?? "", network, true, "spanning_pipe_label_add pipes"));
        if (ids.Count < 2) throw new ArgumentException("spanning_pipe_label_add: give at least two pipes of one run.");
        var anchor = Has(p, "anchor") ? NetworkEditOps.PartId(c.Tr, c.Db, c.Civ, NeedStr(p, "anchor"), network, true, "anchor") : ids[ids.Count / 2];
        if (!ids.Contains(anchor)) throw new ArgumentException("spanning_pipe_label_add: anchor must be one of the pipes.");
        double ratio = DblParam(p, "ratio") ?? 0.5;
        if (ratio < 0 || ratio > 1) throw new ArgumentException("spanning_pipe_label_add: ratio is 0-1.");
        var style = Styles.Id(L(c).PipeLabelStyles.PlanProfileLabelStyles, StrParam(p, "style"), "pipe label style");
        if (StrParam(p, "profile_view") is string pvName)
        {
            var pv = FindProfileView(c.Civ, c.Tr, pvName);
            var parts = new ObjectIdCollection();
            ObjectId anchorPart = ObjectId.Null;
            foreach (var id in ids)
            {
                var part = (CivilDb.Part)c.Tr.GetObject(id, OpenMode.ForRead);
                if (part.ProfileViewPartId.IsNull) throw new ArgumentException($"spanning_pipe_label_add: '{part.Name}' is not shown in a profile view (profile_view_add_parts).");
                parts.Add(part.ProfileViewPartId);
                if (id == anchor) anchorPart = part.ProfileViewPartId;
            }
            var lid = CivilDb.SpanningPipeProfileLabel.Create(parts, anchorPart, pv.ObjectId, ratio, style);
            return new { where = "profile view", profileView = pv.Name, pipes = ids.Count, handle = H(lid), style = Styles.NameOf(c.Tr, style) };
        }
        var col = new ObjectIdCollection(ids.ToArray());
        var planId = CivilDb.SpanningPipeLabel.Create(col, anchor, ratio, style);
        return new { where = "plan", pipes = ids.Count, handle = H(planId), style = Styles.NameOf(c.Tr, style) };
    }

    private static object DepthLabel(EditContext c, JsonElement p)
    {
        var pv = FindProfileView(c.Civ, c.Tr, NeedStr(p, "profile_view"));
        var a = NeedPt(p, "from", "profile_view_depth_label_add");
        var b = NeedPt(p, "to", "profile_view_depth_label_add");
        var style = Styles.Id(L(c).ProfileViewLabelStyles.DepthLabelStyles, StrParam(p, "style"), "profile view depth label style");
        var id = CivilDb.ProfileViewDepthLabel.Create(pv.ObjectId, style, new Point2d(a.X, a.Y), new Point2d(b.X, b.Y));
        return new { profileView = pv.Name, handle = H(id), style = Styles.NameOf(c.Tr, style),
                     note = "from / to are drawing points inside the profile view (profile_sheet_window / list_profile_views give its position)." };
    }

    private static object CrossingPressureLabels(EditContext c, JsonElement p)
    {
        var pv = FindProfileView(c.Civ, c.Tr, NeedStr(p, "profile_view"));
        var net = FindPressureNetwork(c.Civ, c.Tr, NeedStr(p, "pressure_network"));
        double ratio = DblParam(p, "ratio") ?? 0.5;
        // Crossing labels take the pressure pipe "crossing profile" styles (the general pipe label styles are refused).
        var style = Styles.Id(CivilStyles.LabelStylesRootPressurePipesExtension.GetPressurePipeLabelStyles(c.Civ.Styles.LabelStyles).CrossingProfileLabelStyles,
                              StrParam(p, "style"), "pressure pipe crossing profile label style");
        int made = 0, skipped = 0, failed = 0;
        foreach (ObjectId id in net.GetPipeIds())
        {
            var part = (CivilDb.PressurePart)c.Tr.GetObject(id, OpenMode.ForRead);
            ObjectId pvPart = ObjectId.Null;
            try { if (part.GetProfileViewsDisplayingMe().Cast<ObjectId>().Contains(pv.ObjectId)) pvPart = part.ProfileViewPartId; } catch { }
            if (pvPart.IsNull) { skipped++; continue; }
            try { made += CivilDb.CrossingPressurePipeProfileLabel.Create(pvPart, pv.ObjectId, ratio, style).Count; }
            catch (Exception ex) { failed++; if (failed <= 5) c.Warn($"crossing_pressure_labels_add: {part.Name}: {ex.Message}"); }
        }
        if (made == 0) throw new ArgumentException($"crossing_pressure_labels_add: no pipe of '{net.Name}' is shown crossing '{pv.Name}' (profile_view_add_parts first; the network must cross the view's alignment).");
        return new { profileView = pv.Name, pressureNetwork = net.Name, labels = made, notShown = skipped, failed, style = Styles.NameOf(c.Tr, style) };
    }

    /// <summary>PI labels on every PI of an alignment: on each arc and spiral-curve-spiral, and between two tangents that meet without a curve.</summary>
    private static object PiLabels(EditContext c, CivilDb.Alignment a, JsonElement p)
    {
        var ar = L(c).AlignmentLabelStyles;
        // Civil 3D 2027 (live test) accepts the "tangent intersection" label styles for PI labels and refuses the "point of
        // intersection" ones; a named style is looked up in both.
        string? piName = StrParam(p, "pi_style");
        ObjectId st;
        if (piName != null && ar.TangentIntersectionLabelStyles.Contains(piName)) st = ar.TangentIntersectionLabelStyles[piName];
        else if (piName != null) st = Styles.Id(ar.PointOfIntersectionLabelStyles, piName, "alignment PI / tangent intersection label style");
        else st = ar.TangentIntersectionLabelStyles.Count > 0
            ? Styles.Id(ar.TangentIntersectionLabelStyles, null, "alignment tangent intersection label style")
            : Styles.Id(ar.PointOfIntersectionLabelStyles, null, "alignment PI label style");
        // The label attaches to the alignment: it must be open for write.
        if (!a.IsWriteEnabled) a.UpgradeOpen();
        int made = 0, skipped = 0;
        bool triedOther = false;
        var ents = a.Entities;
        for (int i = 0; i < ents.Count; i++)
        {
            var e = ents.GetEntityByOrder(i);
            var next = i + 1 < ents.Count ? ents.GetEntityByOrder(i + 1) : null;
            try
            {
                switch (e)
                {
                    case CivilDb.AlignmentArc arc: CivilDb.AlignmentPILabel.Create(arc, st); made++; break;
                    case CivilDb.AlignmentSCS scs: CivilDb.AlignmentPILabel.Create(scs, st); made++; break;
                    case CivilDb.AlignmentLine line when next is CivilDb.AlignmentLine: CivilDb.AlignmentPILabel.Create(line, st); made++; break;
                    case CivilDb.AlignmentLine: break;
                    default: skipped++; break;
                }
            }
            catch (Exception ex) when (!triedOther && piName == null && ar.PointOfIntersectionLabelStyles.Count > 0)
            {
                // Civil 3D refused the default style: retry this and later PIs with a point of intersection style.
                triedOther = true;
                c.Warn($"alignment_labels_add: tangent intersection style refused ({ex.Message}); trying a point of intersection label style.");
                st = Styles.Id(ar.PointOfIntersectionLabelStyles, null, "alignment PI label style");
                i--;
            }
            catch (Exception ex) { skipped++; c.Warn($"alignment_labels_add: PI at entity {i + 1}: {ex.Message}"); }
        }
        if (made == 0) c.Warn($"alignment_labels_add: '{a.Name}' has no PI that could be labelled (straight alignment?).");
        return new { kind = "PIs", style = Styles.NameOf(c.Tr, st), labels = made, skipped,
                     note = skipped > 0 ? "Skipped: curve groups other than arcs and spiral-curve-spiral (the API labels only those)." : null };
    }

    /// <summary>Profile label groups in a profile view: stations, horizontal geometry points, grade breaks, curves, lines.</summary>
    private static object ProfileLabels(EditContext c, JsonElement p)
    {
        const string op = "profile_labels_add";
        var pv = FindProfileView(c.Civ, c.Tr, NeedStr(p, "profile_view"));
        var a = (CivilDb.Alignment)c.Tr.GetObject(pv.AlignmentId, OpenMode.ForRead);
        var pr = FindProfile(c.Tr, a, NeedStr(p, "profile"));
        var r = L(c).ProfileLabelStyles;
        var made = new List<object>();
        void Add(string kind, ObjectId style, Func<ObjectId> create)
        {
            try { made.Add(new { kind, style = Styles.NameOf(c.Tr, style), handle = H(create()) }); }
            catch (Exception ex) { c.Warn($"{op}: {kind}: {ex.Message}"); }
        }
        if (PositiveParam(p, "major_interval") is double major)
        {
            var ms = Styles.Id(r.MajorStationLabelStyles, StrParam(p, "major_style"), "profile major station label style");
            var gid = CivilDb.ProfileStationLabelGroup.CreateMajor(pv.ObjectId, pr.ObjectId, ms, major);
            made.Add(new { kind = "major stations", interval = major, style = Styles.NameOf(c.Tr, ms), handle = H(gid) });
            if (PositiveParam(p, "minor_interval") is double minor)
            {
                if (minor >= major) throw new ArgumentException($"{op}: minor_interval must be smaller than major_interval.");
                var mn = Styles.Id(r.MinorStationLabelStyles, StrParam(p, "minor_style"), "profile minor station label style");
                Add("minor stations", mn, () => CivilDb.ProfileMinorStationLabelGroup.Create(mn, gid, minor));
            }
        }
        else if (Has(p, "minor_interval")) throw new ArgumentException($"{op}: minor_interval needs major_interval.");
        if (BoolParam(p, "geometry_points") ?? false)
        {
            var st = Styles.Id(r.HorizontalGeometryPointLabelStyles, StrParam(p, "geometry_style"), "profile horizontal geometry point label style");
            Add("horizontal geometry points", st, () => CivilDb.ProfileHorizontalGeometryPointLabelGroup.Create(pv.ObjectId, pr.ObjectId, st));
        }
        if (BoolParam(p, "grade_breaks") ?? false)
        {
            var st = Styles.Id(r.GradeBreakLabelStyles, StrParam(p, "grade_break_style"), "profile grade break label style");
            Add("grade breaks", st, () => CivilDb.ProfilePVILabelGroup.Create(pv.ObjectId, pr.ObjectId, st));
        }
        if (BoolParam(p, "curves") ?? false)
        {
            var st = Styles.Id(r.CurveLabelStyles, StrParam(p, "curve_style"), "profile curve label style");
            Add("crest curves", st, () => CivilDb.ProfileCrestCurveLabelGroup.Create(pv.ObjectId, pr.ObjectId, st));
            Add("sag curves", st, () => CivilDb.ProfileSagCurveLabelGroup.Create(pv.ObjectId, pr.ObjectId, st));
        }
        if (BoolParam(p, "lines") ?? false)
        {
            var st = Styles.Id(r.LineLabelStyles, StrParam(p, "line_style"), "profile line label style");
            Add("lines (grades)", st, () => CivilDb.ProfileLineLabelGroup.Create(pv.ObjectId, pr.ObjectId, st));
        }
        if (made.Count == 0)
            throw new ArgumentException($"{op}: give major_interval (and minor_interval), geometry_points, grade_breaks, curves and / or lines (true); " +
                                        "a requested group that Civil 3D refused is in the warnings.");
        return new { profileView = pv.Name, profile = pr.Name, labelGroups = made };
    }

    /// <summary>Crossing labels for gravity pipes shown crossing a profile view (CrossingPipeProfileLabel, Civil 3D 2027 API).</summary>
    private static object CrossingPipeLabels(EditContext c, JsonElement p)
    {
#if C3D2027
        const string op = "crossing_pipe_labels_add";
        var pv = FindProfileView(c.Civ, c.Tr, NeedStr(p, "profile_view"));
        var net = FindPipeNetwork(c.Civ, c.Tr, NeedStr(p, "network"));
        var names = Has(p, "names") ? StrList(p, "names", 5000).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        var style = Styles.Id(L(c).PipeLabelStyles.CrossProfileLabelStyles, StrParam(p, "style"), "pipe crossing profile label style");
        int made = 0, notShown = 0, failed = 0;
        foreach (ObjectId id in net.GetPipeIds())
        {
            var pipe = (CivilDb.Pipe)c.Tr.GetObject(id, OpenMode.ForRead);
            if (names != null && !names.Contains(pipe.Name)) continue;
            ObjectId pvPart = ObjectId.Null;
            try { if (pipe.GetProfileViewsDisplayingMe().Cast<ObjectId>().Contains(pv.ObjectId)) pvPart = pipe.ProfileViewPartId; } catch { }
            if (pvPart.IsNull) { notShown++; continue; }
            try { made += CivilDb.CrossingPipeProfileLabel.Create(pvPart, pv.ObjectId, style).Count; }
            catch (Exception ex) { failed++; if (failed <= 5) c.Warn($"{op}: {pipe.Name}: {ex.Message}"); }
        }
        if (made == 0)
            throw new ArgumentException($"{op}: no pipe of '{net.Name}' is shown crossing '{pv.Name}' (profile_view_add_parts first; the pipes must cross the view's alignment).");
        return new { profileView = pv.Name, network = net.Name, labels = made, notShown, failed, style = Styles.NameOf(c.Tr, style) };
#else
        throw new NotSupportedException("crossing_pipe_labels_add needs Civil 3D 2027 (CrossingPipeProfileLabel is not in the 2024 / 2025 API). " +
                                        "For pressure pipes use crossing_pressure_labels_add.");
#endif
    }

    /// <summary>Area labels on catchments, and optional labels on each segment of their flow paths.</summary>
    private static object CatchmentLabels(EditContext c, JsonElement p)
    {
        const string op = "catchment_labels_add";
        var names = Has(p, "names") ? StrList(p, "names", 5000).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        string? group = StrParam(p, "group");
        bool area = BoolParam(p, "area") ?? true, flow = BoolParam(p, "flow_segments") ?? false;
        if (!area && !flow) throw new ArgumentException($"{op}: area and flow_segments are both false.");
        var cr = L(c).CatchmentLabelStyles;
        var aS = area ? Styles.Id(cr.AreaLabelStyles, StrParam(p, "area_style"), "catchment area label style") : ObjectId.Null;
        var fS = flow ? Styles.Id(cr.FlowSegmentLabelStyles, StrParam(p, "flow_style"), "flow segment label style") : ObjectId.Null;
        int catchments = 0, areaLabels = 0, flowLabels = 0, failed = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ObjectId gid in c.Civ.GetCatchmentGroups())
        {
            var g = (CivilDb.CatchmentGroup)c.Tr.GetObject(gid, OpenMode.ForRead);
            if (group != null && !SameName(g.Name, group)) continue;
            foreach (ObjectId cid in g.GetAllCatchmentIds())
            {
                var ct = (CivilDb.Catchment)c.Tr.GetObject(cid, OpenMode.ForRead);
                if (names != null && !names.Contains(ct.Name)) continue;
                seen.Add(ct.Name);
                catchments++;
                if (area)
                {
                    try { CivilDb.CatchmentLabel.Create(cid, aS); areaLabels++; }
                    catch (Exception ex) { failed++; if (failed <= 5) c.Warn($"{op}: {ct.Name}: {ex.Message}"); }
                }
                if (flow)
                {
                    try
                    {
                        var path = ct.GetFlowPath();
                        for (int i = 0; i < path.FlowSegmentCount; i++) { CivilDb.FlowSegmentLabel.Create(path.GetFlowSegmentAt(i), fS); flowLabels++; }
                    }
                    catch (Exception ex) { failed++; if (failed <= 5) c.Warn($"{op}: {ct.Name} flow path: {ex.Message}"); }
                }
            }
        }
        if (names != null && seen.Count < names.Count) c.Warn($"{op}: not found: {string.Join(", ", names.Where(n => !seen.Contains(n)))} (list_catchments).");
        if (catchments == 0) throw new ArgumentException($"{op}: no catchment found" + (group != null ? $" in group '{group}'" : "") + " (list_catchments).");
        return new { catchments, areaLabels, flowSegmentLabels = flowLabels, failed,
                     areaStyle = area ? Styles.NameOf(c.Tr, aS) : null, flowStyle = flow ? Styles.NameOf(c.Tr, fS) : null };
    }

    /// <summary>Segment labels: parcel segments get parcel line / curve label styles, lines, arcs, polylines and feature lines get general ones.</summary>
    private static object SegmentLabels(EditContext c, JsonElement p)
    {
        const string op = "segment_labels_add";
        double ratio = DblParam(p, "ratio") ?? 0.5;
        if (ratio < 0 || ratio > 1) throw new ArgumentException($"{op}: ratio is 0-1.");
        var ids = new List<ObjectId>();
        if (Has(p, "handles")) foreach (var h in StrList(p, "handles", 5000)) ids.Add(IdFromHandle(c.Db, h));
        if (BoolParam(p, "all_parcel_segments") ?? false)
        {
            var ms = (BlockTableRecord)c.Tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(c.Db), OpenMode.ForRead);
            foreach (ObjectId id in ms) if (id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(CivilDb.ParcelSegment)))) ids.Add(id);
            if (ids.Count == 0) throw new ArgumentException($"{op}: the drawing has no parcel segments in model space.");
        }
        if (ids.Count == 0) throw new ArgumentException($"{op}: give handles and / or all_parcel_segments: true.");
        var pr = L(c).ParcelLabelStyles;
        ObjectId pL = ObjectId.Null, pC = ObjectId.Null, gL = ObjectId.Null, gC = ObjectId.Null;
        int parcel = 0, general = 0, failed = 0;
        var handles = new List<string>();
        foreach (var id in ids.Distinct())
        {
            var ent = c.Tr.GetObject(id, OpenMode.ForRead);
            try
            {
                ObjectId lid;
                if (ent is CivilDb.ParcelSegment)
                {
                    if (pL.IsNull) { pL = Styles.Id(pr.LineLabelStyles, StrParam(p, "line_style"), "parcel line label style");
                                     pC = Styles.Id(pr.CurveLabelStyles, StrParam(p, "curve_style"), "parcel curve label style"); }
                    lid = CivilDb.ParcelSegmentLabel.Create(id, ratio, pL, pC); parcel++;
                }
                else if (ent is Line or Arc or Polyline or Polyline2d or Polyline3d or CivilDb.FeatureLine)
                {
                    if (gL.IsNull) { gL = Styles.Id(L(c).GeneralLineLabelStyles, StrParam(p, "line_style"), "general line label style");
                                     gC = Styles.Id(L(c).GeneralCurveLabelStyles, StrParam(p, "curve_style"), "general curve label style"); }
                    lid = CivilDb.GeneralSegmentLabel.Create(id, ratio, gL, gC); general++;
                }
                else { failed++; c.Warn($"{op}: {H(id)} is a {ent.GetType().Name}, not a parcel segment, line, arc, polyline or feature line."); continue; }
                handles.Add(H(lid));
            }
            catch (Exception ex) { failed++; if (failed <= 5) c.Warn($"{op}: {H(id)}: {ex.Message}"); }
        }
        if (parcel + general == 0) throw new ArgumentException($"{op}: no segment could be labelled (see warnings).");
        return new { parcelSegmentLabels = parcel, generalSegmentLabels = general, failed, ratio, labels = handles.Count <= 200 ? handles : handles.Take(200).ToList(),
                     note = "One label per object, at 'ratio' along it." };
    }
}
