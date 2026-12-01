namespace C3dMcpBridge;

/// <summary>
/// Section view labels (v0.26, roadmap C): network part labels in section views (gravity pipes and structures, pressure
/// pipes, fittings and appurtenances), section label groups (offsets, grade breaks, segments, corridor points) for one
/// sampled source, sample line labels, and single section view labels (depth, offset-elevation).
/// Without a style name the drawing's 'Standard' (or first) style of that kind is used.
/// </summary>
internal static class SectionLabelOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["section_labels_add"] = SectionLabels;
        ops["section_view_label_add"] = SectionViewLabel;
    }

    private static CivilStyles.LabelStylesRoot L(EditContext c) => c.Civ.Styles.LabelStyles;

    /// <summary>The section views of a sample line group (all, or the ones named / given by handle), with their sample line.</summary>
    internal static List<(CivilDb.SampleLine line, CivilDb.SectionView view)> GroupViews(EditContext c, CivilDb.SampleLineGroup g, JsonElement p, string op)
    {
        var wanted = Has(p, "section_views") ? StrList(p, "section_views", 2000).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<(CivilDb.SampleLine, CivilDb.SectionView)>();
        foreach (var sl in AlignmentRead.SampleLines(c.Tr, g))
            foreach (ObjectId vid in sl.GetSectionViewIds())
            {
                var v = (CivilDb.SectionView)c.Tr.GetObject(vid, OpenMode.ForRead);
                if (wanted != null)
                {
                    string? hit = wanted.Contains(v.Name) ? v.Name : wanted.Contains(H(vid)) ? H(vid) : null;
                    if (hit == null) continue;
                    found.Add(hit);
                }
                list.Add((sl, v));
            }
        if (wanted != null && found.Count < wanted.Count)
            throw new ArgumentException($"{op}: not a section view of '{g.Name}': {string.Join(", ", wanted.Where(w => !found.Contains(w)))}. Use list_section_views.");
        if (list.Count == 0) throw new ArgumentException($"{op}: '{g.Name}' has no section views (section_views_create).");
        return list;
    }

    /// <summary>The section of a sample line cut from one source (by source object or by source name), or null.</summary>
    private static ObjectId SectionOf(EditContext c, CivilDb.SampleLine sl, ObjectId sourceId, string? sourceName)
    {
        foreach (ObjectId sid in sl.GetSectionIds())
        {
            if (c.Tr.GetObject(sid, OpenMode.ForRead) is not CivilDb.Section s) continue;
            ObjectId src = ObjectId.Null;
            try { src = s.SourceId; } catch { }
            if (!sourceId.IsNull && src == sourceId) return sid;
            string? n = null;
            try { n = s.SourceName; } catch { }
            if (sourceName != null && n != null && SameName(n, sourceName)) return sid;
        }
        return ObjectId.Null;
    }

    private static object SectionLabels(EditContext c, JsonElement p)
    {
        const string op = "section_labels_add";
        var al = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"));
        string group = NeedStr(p, "group");
        var g = TryFindSampleLineGroup(c.Tr, al, group) ?? throw new ArgumentException($"Sample line group '{group}' not found on '{al.Name}'. Use list_sample_lines.");
        var result = new Dictionary<string, object?> { ["alignment"] = al.Name, ["group"] = g.Name };
        bool any = false;

        if (BoolParam(p, "sample_lines") ?? false)
        {
            var st = Styles.Id(L(c).SampleLineLabelStyles.LabelStyles, StrParam(p, "sample_line_style"), "sample line label style");
            var gid = CivilDb.SampleLineLabelGroup.Create(g.ObjectId, st);
            result["sampleLineLabels"] = new { style = Styles.NameOf(c.Tr, st), handle = H(gid) };
            any = true;
        }

        bool wantsViews = Has(p, "network") || Has(p, "source");
        if (wantsViews)
        {
            var views = GroupViews(c, g, p, op);
            result["sectionViews"] = views.Count;
            if (StrParam(p, "network") is string netName) { result["parts"] = PartLabels(c, p, views, netName); any = true; }
            if (StrParam(p, "source") is string src) { result["groups"] = SourceGroups(c, p, views, src); any = true; }
        }
        if (!any) throw new ArgumentException($"{op}: give network (part labels), source (offset / grade break / segment / corridor point labels) and / or sample_lines: true.");
        return result;
    }

    // ------------------------------------------------------------------ network parts in section views

    private static object PartLabels(EditContext c, JsonElement p, List<(CivilDb.SampleLine line, CivilDb.SectionView view)> views, string netName)
    {
        const string op = "section_labels_add";
        if (TryFindPressureNetwork(c.Civ, c.Tr, netName) is { } pnet) return PressurePartLabels(c, p, views, pnet);
        var net = FindPipeNetwork(c.Civ, c.Tr, netName);
        bool pipes = BoolParam(p, "pipes") ?? true, structures = BoolParam(p, "structures") ?? true;
        if (!pipes && !structures) throw new ArgumentException($"{op}: pipes and structures are both false.");
        var pipeStyle = pipes ? Styles.Id(L(c).PipeLabelStyles.CrossSectionLabelStyles, StrParam(p, "pipe_style"), "pipe section label style") : ObjectId.Null;
        var structStyle = structures ? Styles.Id(L(c).StructureLabelStyles.LabelStyles, StrParam(p, "structure_style"), "structure label style") : ObjectId.Null;
        int pipeLabels = 0, structLabels = 0, failed = 0, noSection = 0, notCut = 0;
        var parts = new List<(ObjectId id, bool isPipe)>();
        if (pipes) foreach (ObjectId id in net.GetPipeIds()) parts.Add((id, true));
        if (structures) foreach (ObjectId id in net.GetStructureIds()) parts.Add((id, false));
        foreach (var (line, view) in views)
        {
            var sec = SectionOf(c, line, net.ObjectId, net.Name);
            if (sec.IsNull) { noSection++; continue; }
            foreach (var (id, isPipe) in parts)
            {
                var part = (CivilDb.Part)c.Tr.GetObject(id, OpenMode.ForRead);
                bool shown = false;
                try { shown = part.GetSectionViewsDisplayingMe().Cast<ObjectId>().Contains(view.ObjectId); } catch { }
                if (!shown) continue;
                try
                {
                    if (isPipe) { CivilDb.PipeSectionLabel.Create(view.ObjectId, id, sec, 0, pipeStyle); pipeLabels++; }
                    else { CivilDb.StructureSectionLabel.Create(view.ObjectId, id, sec, 0, structStyle); structLabels++; }
                }
                // Shown in the group's views but not cut by this sample line: nothing to label here.
                catch (Exception ex) when (ex.Message.Contains("not the source", StringComparison.OrdinalIgnoreCase)) { notCut++; }
                catch (Exception ex) { failed++; if (failed <= 5) c.Warn($"{op}: {part.Name} in '{view.Name}': {ex.Message}"); }
            }
        }
        if (noSection == views.Count)
            throw new ArgumentException($"{op}: no section of '{net.Name}' at these sample lines (sample_sources_set, then parts_to_section_views).");
        if (pipeLabels + structLabels == 0)
            throw new ArgumentException($"{op}: no part of '{net.Name}' is shown in these section views (parts_to_section_views first).");
        return new
        {
            network = net.Name, kind = "gravity", pipeLabels, structureLabels = structLabels, failed, notCutHere = notCut, viewsWithoutSection = noSection,
            pipeStyle = pipes ? Styles.NameOf(c.Tr, pipeStyle) : null, structureStyle = structures ? Styles.NameOf(c.Tr, structStyle) : null,
        };
    }

    private static object PressurePartLabels(EditContext c, JsonElement p, List<(CivilDb.SampleLine line, CivilDb.SectionView view)> views,
                                             CivilDb.PressurePipeNetwork net)
    {
        const string op = "section_labels_add";
        bool pipes = BoolParam(p, "pipes") ?? true, fittings = BoolParam(p, "fittings") ?? true, apps = BoolParam(p, "appurtenances") ?? true;
        if (!pipes && !fittings && !apps) throw new ArgumentException($"{op}: pipes, fittings and appurtenances are all false.");
        double ratio = DblParam(p, "ratio") ?? 0.5;
        if (ratio < 0 || ratio > 1) throw new ArgumentException($"{op}: ratio is 0-1.");
        double near = PositiveParam(p, "near") ?? 0.5;
        var root = L(c);
        var ps = pipes ? Styles.Id(CivilStyles.LabelStylesRootPressurePipesExtension.GetPressurePipeLabelStyles(root).CrossingSectionLabelStyles,
                                   StrParam(p, "pressure_pipe_style"), "pressure pipe section label style") : ObjectId.Null;
        var fs = fittings ? Styles.Id(Styles.PressureFittingLabels(c.Civ), StrParam(p, "fitting_style"), "pressure fitting label style") : ObjectId.Null;
        var aps = apps ? Styles.Id(Styles.PressureAppurtenanceLabels(c.Civ), StrParam(p, "appurtenance_style"), "pressure appurtenance label style") : ObjectId.Null;
        var dir = Vector3d.YAxis;
        var anchor = Autodesk.Civil.DimensionAnchorOptionType.Default;
        int pl = 0, fl = 0, al = 0, failed = 0, noSection = 0;
        foreach (var (line, view) in views)
        {
            var sec = SectionOf(c, line, net.ObjectId, net.Name);
            if (sec.IsNull) { noSection++; continue; }
            var cut = LinePoints(line);
            if (cut.Count < 2) continue;
            if (pipes)
                foreach (ObjectId id in net.GetPipeIds())
                {
                    var pipe = (CivilDb.PressurePipe)c.Tr.GetObject(id, OpenMode.ForRead);
                    if (!Crosses(cut, pipe.StartPoint, pipe.EndPoint)) continue;
                    try { CivilDb.PressurePipeSectionLabel.Create(view.ObjectId, id, sec, 0, ratio, dir, ps, anchor, 0); pl++; }
                    catch (Exception ex) { failed++; if (failed <= 5) c.Warn($"{op}: {pipe.Name} in '{view.Name}': {ex.Message}"); }
                }
            if (fittings)
                foreach (ObjectId id in net.GetFittingIds())
                {
                    var f = (CivilDb.PressureFitting)c.Tr.GetObject(id, OpenMode.ForRead);
                    if (Distance(cut, f.Location) > near) continue;
                    try { CivilDb.PressureFittingSectionLabel.Create(view.ObjectId, id, sec, 0, ratio, dir, fs, anchor, 0); fl++; }
                    catch (Exception ex) { failed++; if (failed <= 5) c.Warn($"{op}: {f.Name} in '{view.Name}': {ex.Message}"); }
                }
            if (apps)
                foreach (ObjectId id in net.GetAppurtenanceIds())
                {
                    var a = (CivilDb.PressureAppurtenance)c.Tr.GetObject(id, OpenMode.ForRead);
                    if (Distance(cut, a.Location) > near) continue;
                    try { CivilDb.PressureAppurtenanceSectionLabel.Create(view.ObjectId, id, sec, 0, ratio, dir, aps, anchor, 0); al++; }
                    catch (Exception ex) { failed++; if (failed <= 5) c.Warn($"{op}: {a.Name} in '{view.Name}': {ex.Message}"); }
                }
        }
        if (noSection == views.Count)
            throw new ArgumentException($"{op}: no section of '{net.Name}' at these sample lines (sample_sources_set with the pressure network first).");
        if (pl + fl + al == 0)
            throw new ArgumentException($"{op}: no part of '{net.Name}' crosses these sample lines" + (failed > 0 ? " that Civil 3D could label (see warnings)." : "."));
        return new
        {
            network = net.Name, kind = "pressure", pipeLabels = pl, fittingLabels = fl, appurtenanceLabels = al, failed, viewsWithoutSection = noSection,
            note = $"Pipes are labelled where they cross the sample line; fittings and appurtenances within {near} m of it.",
        };
    }

    private static List<Point2d> LinePoints(CivilDb.SampleLine sl)
    {
        var pts = new List<Point2d>();
        try { foreach (CivilDb.SampleLineVertex v in sl.Vertices) pts.Add(new Point2d(v.Location.X, v.Location.Y)); } catch { }
        return pts;
    }

    internal static bool Crosses(List<Point2d> cut, Point3d a3, Point3d b3)
    {
        var a = new Point2d(a3.X, a3.Y); var b = new Point2d(b3.X, b3.Y);
        for (int i = 0; i + 1 < cut.Count; i++)
            if (SegmentsIntersect(cut[i], cut[i + 1], a, b)) return true;
        return false;
    }

    private static double Cross(Point2d o, Point2d a, Point2d b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

    private static bool SegmentsIntersect(Point2d p1, Point2d p2, Point2d q1, Point2d q2)
    {
        double d1 = Cross(q1, q2, p1), d2 = Cross(q1, q2, p2), d3 = Cross(p1, p2, q1), d4 = Cross(p1, p2, q2);
        return (d1 * d2 <= 0) && (d3 * d4 <= 0) && !(d1 == 0 && d2 == 0 && d3 == 0 && d4 == 0);
    }

    private static double Distance(List<Point2d> cut, Point3d p3)
    {
        var p = new Point2d(p3.X, p3.Y);
        double best = double.MaxValue;
        for (int i = 0; i + 1 < cut.Count; i++)
        {
            var a = cut[i]; var d = cut[i + 1] - a; double len2 = d.DotProduct(d);
            double t = len2 <= 0 ? 0 : Math.Clamp((p - a).DotProduct(d) / len2, 0, 1);
            best = Math.Min(best, (a + d * t).GetDistanceTo(p));
        }
        return best;
    }

    // ------------------------------------------------------------------ section label groups for one source

    private static object SourceGroups(EditContext c, JsonElement p, List<(CivilDb.SampleLine line, CivilDb.SectionView view)> views, string source)
    {
        const string op = "section_labels_add";
        var sr = L(c).SectionLabelStyles;
        double? major = PositiveParam(p, "major_offset"), minor = PositiveParam(p, "minor_offset");
        if (minor != null && major == null) throw new ArgumentException($"{op}: minor_offset needs major_offset.");
        if (minor != null && minor >= major) throw new ArgumentException($"{op}: minor_offset must be smaller than major_offset.");
        bool gb = BoolParam(p, "grade_breaks") ?? false, seg = BoolParam(p, "segments") ?? false, cp = BoolParam(p, "corridor_points") ?? false;
        if (major == null && !gb && !seg && !cp)
            throw new ArgumentException($"{op}: with source give major_offset (and minor_offset), grade_breaks, segments and / or corridor_points.");
        var majS = major != null ? Styles.Id(sr.MajorOffsetLabelStyles, StrParam(p, "major_offset_style"), "section major offset label style") : ObjectId.Null;
        var minS = minor != null ? Styles.Id(sr.MinorOffsetLabelStyles, StrParam(p, "minor_offset_style"), "section minor offset label style") : ObjectId.Null;
        var gbS = gb ? Styles.Id(sr.GradeBreakLabelStyles, StrParam(p, "grade_break_style"), "section grade break label style") : ObjectId.Null;
        var segS = seg ? Styles.Id(sr.SegmentLabelStyles, StrParam(p, "segment_style"), "section segment label style") : ObjectId.Null;
        var cpS = cp ? Styles.Id(sr.CorridorPointLabelStyles, StrParam(p, "corridor_point_style"), "section corridor point label style") : ObjectId.Null;
        int made = 0, noSection = 0, failed = 0;
        foreach (var (line, view) in views)
        {
            var sec = SectionOf(c, line, ObjectId.Null, source);
            if (sec.IsNull) { noSection++; continue; }
            void Try(string what, Func<ObjectId> make)
            {
                try { make(); made++; }
                catch (Exception ex) { failed++; if (failed <= 5) c.Warn($"{op}: {what} in '{view.Name}': {ex.Message}"); }
            }
            if (major is double mj)
            {
                ObjectId gid = ObjectId.Null;
                Try("major offsets", () => gid = CivilDb.SectionOffsetLabelGroup.CreateMajor(view.ObjectId, sec, mj, majS));
                if (minor is double mn && !gid.IsNull) Try("minor offsets", () => CivilDb.SectionMinorOffsetLabelGroup.Create(gid, mn, minS));
            }
            if (gb) Try("grade breaks", () => CivilDb.SectionGradeBreakLabelGroup.Create(view.ObjectId, sec, gbS));
            if (seg) Try("segments", () => CivilDb.SectionSegmentLabelGroup.Create(view.ObjectId, sec, segS));
            if (cp) Try("corridor points", () => CivilDb.SectionCorridorPointLabelGroup.Create(view.ObjectId, sec, cpS));
        }
        if (noSection == views.Count)
            throw new ArgumentException($"{op}: '{source}' has no section at these sample lines (sample_sources_set lists the source names and switches them on).");
        if (made == 0) throw new ArgumentException($"{op}: no label group could be added for '{source}' (see warnings).");
        return new
        {
            source, labelGroups = made, failed, viewsWithoutSection = noSection,
            styles = new
            {
                majorOffset = major != null ? Styles.NameOf(c.Tr, majS) : null, minorOffset = minor != null ? Styles.NameOf(c.Tr, minS) : null,
                gradeBreak = gb ? Styles.NameOf(c.Tr, gbS) : null, segment = seg ? Styles.NameOf(c.Tr, segS) : null,
                corridorPoint = cp ? Styles.NameOf(c.Tr, cpS) : null,
            },
        };
    }

    // ------------------------------------------------------------------ one label in one section view

    private static CivilDb.SectionView FindSectionView(EditContext c, string nameOrHandle)
    {
        foreach (var a in Alignments(c.Civ, c.Tr))
            foreach (var g in SampleLineGroups(c.Tr, a))
                foreach (var sl in AlignmentRead.SampleLines(c.Tr, g))
                    foreach (ObjectId vid in sl.GetSectionViewIds())
                    {
                        var v = (CivilDb.SectionView)c.Tr.GetObject(vid, OpenMode.ForRead);
                        if (SameName(v.Name, nameOrHandle) || string.Equals(H(vid), nameOrHandle, StringComparison.OrdinalIgnoreCase)) return v;
                    }
        throw new ArgumentException($"Section view '{nameOrHandle}' not found. Use list_section_views.");
    }

    private static object SectionViewLabel(EditContext c, JsonElement p)
    {
        const string op = "section_view_label_add";
        var v = FindSectionView(c, NeedStr(p, "section_view"));
        string type = Choice(p, "type", "offset_elevation", "offset_elevation", "depth");
        if (type == "depth")
        {
            var a = NeedPt(p, "from", op);
            var b = NeedPt(p, "to", op);
            var id = CivilDb.SectionViewDepthLabel.Create(v.ObjectId, new Point2d(a.X, a.Y), new Point2d(b.X, b.Y));
            return new { sectionView = v.Name, type, handle = H(id),
                         note = "from / to are drawing points inside the section view; the depth label style is the drawing's default (the API takes no depth style here)." };
        }
        double off = NeedDbl(p, "offset"), elev = NeedDbl(p, "elevation");
        if (off < v.OffsetLeft - 1e-6 || off > v.OffsetRight + 1e-6)
            c.Warn($"{op}: offset {off} is outside the view's offset range {R3(v.OffsetLeft)} to {R3(v.OffsetRight)}.");
        var st = Styles.Id(L(c).SectionViewLabelStyles.OffsetElevationLabelStyles, StrParam(p, "style"), "section view offset elevation label style");
        var ms = Styles.Id(c.Civ.Styles.MarkerStyles, StrParam(p, "marker_style"), "marker style");
        var lid = CivilDb.SectionViewOffsetElevationLabel.Create(v.ObjectId, off, elev, st, ms);
        return new { sectionView = v.Name, type, offset = off, elevation = elev, handle = H(lid),
                     style = Styles.NameOf(c.Tr, st), markerStyle = Styles.NameOf(c.Tr, ms) };
    }
}
