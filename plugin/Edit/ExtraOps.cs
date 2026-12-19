namespace C3dMcpBridge;

/// <summary>
/// Civil 3D additions of 0.18: profiles derived from other objects, corridor baselines / regions / surface boundaries,
/// surface extraction, curved gravity pipes and part swaps, pressure run bends and merges, section view volume tables.
/// </summary>
internal static class ExtraOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["profile_derive"] = ProfileDerive;
        ops["corridor_baseline_add"] = CorridorBaselineAdd;
        ops["corridor_region_edit"] = CorridorRegionEdit;
        ops["corridor_surface_set"] = CorridorSurfaceSet;
        ops["surface_extract"] = SurfaceExtract;
        ops["pipe_curved_add"] = PipeCurvedAdd;
        ops["part_swap"] = PartSwap;
        ops["parts_to_section_views"] = PartsToSectionViews;
        ops["pressure_run_edit"] = PressureRunEdit;
        ops["section_volume_tables"] = SectionVolumeTables;
    }

    private static void Rebuild(EditContext c, CivilDb.Corridor cor)
    {
        try { cor.Rebuild(); }
        catch (Exception ex) { c.Warn($"corridor '{cor.Name}' did not rebuild: {ex.Message}"); }
        CorridorOps.RebuildCorridorSurfaces(c, cor);
    }

    // ---------------------------------------------------------------- profiles

    /// <summary>A profile from a corridor feature line, an offset profile at a slope, or a static copy of a profile.</summary>
    private static object ProfileDerive(EditContext c, JsonElement p)
    {
        string kind = Choice(p, "kind", "", "corridor_feature_line", "offset_slope", "static_copy");
        string name = NeedStr(p, "name");
        var layer = c.Layer(p);
        var style = Styles.Id(c.Civ.Styles.ProfileStyles, StrParam(p, "style"), "profile style");
        var labels = Styles.Id(c.Civ.Styles.LabelSetStyles.ProfileLabelSetStyles, StrParam(p, "label_set"), "profile label set");
        ObjectId id;
        string on;
        switch (kind)
        {
            case "corridor_feature_line":
            {
                var cor = FindCorridor(c.Civ, c.Tr, NeedStr(p, "corridor"));
                var fl = CorridorFeatureLine(cor, StrParam(p, "baseline"), NeedStr(p, "code"), IndexParam(p, "index", 0, 1000));
                var al = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"));
                id = CivilDb.Profile.CreateFromFeatureLine(name, fl, al.ObjectId, layer, style, labels);
                on = al.Name;
                break;
            }
            case "offset_slope":
            {
                // the offset alignment's parent profile, projected at a cross slope
                var off = FindAlignment(c.Civ, c.Tr, NeedStr(p, "offset_alignment"));
                if (off.AlignmentType != CivilDb.AlignmentType.Offset)
                    throw new ArgumentException($"profile_derive: '{off.Name}' is not an offset alignment.");
                var parent = (CivilDb.Alignment)c.Tr.GetObject(off.OffsetAlignmentInfo.ParentAlignmentId, OpenMode.ForRead);
                var src = FindProfile(c.Tr, parent, NeedStr(p, "profile"), OpenMode.ForWrite);
                id = src.CreateOffsetProfileBySlope(name, off.ObjectId, style, NeedDbl(p, "slope_percent") / 100.0);
                on = off.Name;
                break;
            }
            default:
            {
                var al = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"));
                var src = FindProfile(c.Tr, al, NeedStr(p, "profile"));
                try { id = CivilDb.Profile.CreateStaticFGFromProfile(name, src.ObjectId, layer, style, labels); }
                catch (Exception ex)
                {
                    throw new ArgumentException($"profile_derive: no static copy of '{src.Name}' ({src.ProfileType}): {ex.Message} " +
                                                "Static copies are made from corridor and offset profiles (not from surface or layout profiles).");
                }
                on = al.Name;
                break;
            }
        }
        var pr = (CivilDb.Profile)c.Tr.GetObject(id, OpenMode.ForRead);
        return new
        {
            kind, profile = name, alignment = on, handle = H(id), type = Safe(() => pr.ProfileType.ToString()),
            startStation = Safe(() => R3(pr.StartingStation)), endStation = Safe(() => R3(pr.EndingStation)),
            minElevation = Safe(() => R3(pr.ElevationMin)), maxElevation = Safe(() => R3(pr.ElevationMax)),
        };
    }

    /// <summary>A corridor feature line by code on a baseline (main baseline feature lines; the index-th one for that code).</summary>
    internal static CivilDb.CorridorFeatureLine CorridorFeatureLine(CivilDb.Corridor cor, string? baseline, string code, int index)
    {
        var bl = baseline == null ? cor.Baselines[0] : cor.Baselines[baseline];
        var map = bl.MainBaselineFeatureLines.FeatureLineCollectionMap;
        if (!map.CodeNames().Any(n => SameName(n, code)))
            throw new ArgumentException($"Code '{code}' has no feature line on baseline '{bl.Name}'. Codes: {string.Join(", ", map.CodeNames())}.");
        var col = map[map.CodeNames().First(n => SameName(n, code))];
        if (index >= col.Count) throw new ArgumentException($"Code '{code}' has {col.Count} feature line(s) on '{bl.Name}'; index {index} is out of range.");
        return col[index];
    }

    // ---------------------------------------------------------------- corridors

    internal static CivilDb.Baseline Baseline(CivilDb.Corridor cor, string? name)
    {
        if (name == null) return cor.Baselines[0];
        try { return cor.Baselines[name]; }
        catch { throw new ArgumentException($"Baseline '{name}' not found on corridor '{cor.Name}'. Use list_corridors."); }
    }

    internal static CivilDb.BaselineRegion Region(CivilDb.Baseline bl, string name)
    {
        try { return bl.BaselineRegions[name]; }
        catch { throw new ArgumentException($"Region '{name}' not found on baseline '{bl.Name}'. Use list_corridors."); }
    }

    /// <summary>Another baseline (alignment + profile) with a first region.</summary>
    private static object CorridorBaselineAdd(EditContext c, JsonElement p)
    {
        var cor = FindCorridor(c.Civ, c.Tr, NeedStr(p, "corridor"), OpenMode.ForWrite);
        var al = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"));
        var pr = FindProfile(c.Tr, al, NeedStr(p, "profile"));
        string name = StrParam(p, "name") ?? $"BL-{cor.Baselines.Count + 1}";
        var bl = cor.Baselines.Add(name, al.ObjectId, pr.ObjectId);
        object? region = null;
        if (StrParam(p, "assembly") is { Length: > 0 } asm)
        {
            var a = FindAssembly(c.Civ, c.Tr, asm);
            string rn = StrParam(p, "region") ?? "RG-1";
            var rg = DblParam(p, "start_station") is double s && DblParam(p, "end_station") is double e
                ? bl.BaselineRegions.Add(rn, a.ObjectId, s, e) : bl.BaselineRegions.Add(rn, a.ObjectId);
            region = new { name = rg.Name, start = R3(rg.StartStation), end = R3(rg.EndStation) };
        }
        if (BoolParam(p, "rebuild") ?? true) Rebuild(c, cor);
        return new { corridor = cor.Name, baseline = bl.Name, alignment = al.Name, profile = pr.Name, region };
    }

    /// <summary>
    /// Regions of a baseline: add one, split one at a station, merge a run of regions, move a region's start / end,
    /// add or delete extra stations, and set the assembly frequency.
    /// </summary>
    private static object CorridorRegionEdit(EditContext c, JsonElement p)
    {
        var cor = FindCorridor(c.Civ, c.Tr, NeedStr(p, "corridor"), OpenMode.ForWrite);
        var bl = Baseline(cor, StrParam(p, "baseline"));
        var done = new List<string>();
        object? frequency = null;

        if (Has(p, "add"))
        {
            var e = p.GetProperty("add");
            var a = FindAssembly(c.Civ, c.Tr, NeedStr(e, "assembly"));
            var rg = bl.BaselineRegions.Add(NeedStr(e, "name"), a.ObjectId, NeedDbl(e, "start_station"), NeedDbl(e, "end_station"));
            done.Add($"added {rg.Name} {R3(rg.StartStation)}-{R3(rg.EndStation)}");
        }
        if (Has(p, "merge"))
        {
            var names = StrList(p, "merge", 2);
            if (names.Count != 2) throw new ArgumentException("corridor_region_edit: merge is [first region, last region].");
            var first = Region(bl, names[0]); var last = Region(bl, names[1]);
            first.Merge(first, last);
            done.Add($"merged {names[0]}..{names[1]}");
        }
        if (StrParam(p, "region") is { Length: > 0 } rname)
        {
            var rg = Region(bl, rname);
            if (DblParam(p, "start_station") is double s) { rg.StartStation = s; done.Add($"start {s}"); }
            if (DblParam(p, "end_station") is double e) { rg.EndStation = e; done.Add($"end {e}"); }
            foreach (var st in ArrParam(p, "add_stations", 1000))
            {
                if (st.ValueKind == JsonValueKind.Number) rg.AddStation(st.GetDouble(), "");
                else rg.AddStation(NeedDbl(st, "station"), StrParam(st, "description") ?? "");
            }
            if (Has(p, "add_stations")) done.Add("stations added");
            foreach (double st in Has(p, "delete_stations") ? NumList(p, "delete_stations", 1000) : new List<double>())
                rg.DeleteStation(st);
            if (Has(p, "delete_stations")) done.Add("stations deleted");
            if (Has(p, "frequency"))
            {
                var f = p.GetProperty("frequency");
                var set = rg.AppliedAssemblySetting;
                if (DblParam(f, "tangents") is double t) set.FrequencyAlongTangents = t;
                if (DblParam(f, "curves") is double cu) set.FrequencyAlongCurves = cu;
                if (DblParam(f, "spirals") is double sp) set.FrequencyAlongSpirals = sp;
                if (DblParam(f, "profile_curves") is double pc) set.FrequencyAlongProfileCurves = pc;
                // 0.33: the rest of the Frequency dialog.
                if (DblParam(f, "target_curves") is double tc) set.FrequencyAlongTargetCurves = tc;
                if (DblParam(f, "mod_curves") is double mc) set.MODAlongCurves = mc;
                if (DblParam(f, "mod_target_curves") is double mt) set.MODAlongTargetCurves = mt;
                if (StrParam(f, "curve_option") is { Length: > 0 })
                    set.CorridorAlongCurvesOption = Choice(f, "curve_option", "", "at_increment", "by_curvature", "both") switch
                    {
                        "at_increment" => Autodesk.Civil.CorridorAlongCurveOption.CurveAtIncrement,
                        "by_curvature" => Autodesk.Civil.CorridorAlongCurveOption.CurveByCurvature,
                        _ => Autodesk.Civil.CorridorAlongCurveOption.CurveBoth,
                    };
                if (StrParam(f, "target_curve_option") is { Length: > 0 })
                    set.TargetCurveOption = Choice(f, "target_curve_option", "", "none", "at_increment", "by_curvature") switch
                    {
                        "at_increment" => Autodesk.Civil.CorridorAlongOffsetTargetCurveOption.TargetCurveAtIncrement,
                        "by_curvature" => Autodesk.Civil.CorridorAlongOffsetTargetCurveOption.TargetCurveByCurvature,
                        _ => Autodesk.Civil.CorridorAlongOffsetTargetCurveOption.TargetCurveNone,
                    };
                if (BoolParam(f, "at_horizontal_geometry") is bool hg) set.AppliedAtHorizontalGeometryPoints = hg;
                if (BoolParam(f, "at_profile_geometry") is bool pg) set.AppliedAtProfileGeometryPoints = pg;
                if (BoolParam(f, "at_profile_high_low") is bool hl) set.AppliedAtProfileHighLowPoints = hl;
                if (BoolParam(f, "at_superelevation_critical") is bool sc) set.AppliedAtSuperelevationCriticalPoints = sc;
                if (BoolParam(f, "at_offset_target_geometry") is bool og) set.AppliedAtOffsetTargetGeometryPoints = og;
                if (BoolParam(f, "adjacent_to_offset_target_ends") is bool ae) set.AppliedAdjacentToOffsetTargetStartEnd = ae;
                done.Add("frequency");
                frequency = new
                {
                    tangents = R3(set.FrequencyAlongTangents), curves = R3(set.FrequencyAlongCurves), spirals = R3(set.FrequencyAlongSpirals),
                    profile_curves = R3(set.FrequencyAlongProfileCurves), target_curves = Safe(() => R3(set.FrequencyAlongTargetCurves)),
                    mod_curves = Safe(() => R3(set.MODAlongCurves)), curve_option = Safe(() => set.CorridorAlongCurvesOption.ToString()),
                    target_curve_option = Safe(() => set.TargetCurveOption.ToString()),
                    at_horizontal_geometry = Safe(() => set.AppliedAtHorizontalGeometryPoints), at_profile_geometry = Safe(() => set.AppliedAtProfileGeometryPoints),
                    at_profile_high_low = Safe(() => set.AppliedAtProfileHighLowPoints), at_superelevation_critical = Safe(() => set.AppliedAtSuperelevationCriticalPoints),
                    at_offset_target_geometry = Safe(() => set.AppliedAtOffsetTargetGeometryPoints),
                };
            }
            if (BoolParam(p, "clear_stations") == true) { rg.ClearAdditionalStations(); done.Add("extra stations cleared"); }
            foreach (double st in Has(p, "remove_overridden") ? NumList(p, "remove_overridden", 1000) : new List<double>())
            {
                if (!rg.RemoveOverriddenStation(st))
                    throw new ArgumentException($"corridor_region_edit: '{rg.Name}' has no overridden station at {st} (get_corridor_regions).");
                done.Add($"override at {st} removed");
            }
            if (StrParam(p, "match_from") is { Length: > 0 } from)
            {
                var src = Region(bl, from);
                if (src.Name == rg.Name) throw new ArgumentException("corridor_region_edit: match_from is the region itself.");
                var what = Choice(p, "match_option", "all", "all", "assembly_and_target", "frequency") switch
                {
                    "assembly_and_target" => CivilDb.RegionMatchType.AssemblyAndTarget,
                    "frequency" => CivilDb.RegionMatchType.Frequency,
                    _ => CivilDb.RegionMatchType.All,
                };
                rg.Match(src, what);
                done.Add($"matched {what} from {src.Name}");
            }
            if (DblParam(p, "split_at") is double at)
            {
                var second = rg.Split(at);
                done.Add($"split at {at}: new region {second.Name}");
            }
        }
        if (BoolParam(p, "rebuild") ?? true) Rebuild(c, cor);
        var regions = new List<object>();
        foreach (CivilDb.BaselineRegion r in bl.BaselineRegions)
            regions.Add(new { name = r.Name, start = R3(r.StartStation), end = R3(r.EndStation), extraStations = Safe(() => r.AdditionalStations().Select(R3).ToList()) });
        return new { corridor = cor.Name, baseline = bl.Name, done, regions, frequency };
    }

    /// <summary>Boundaries, masks and feature-line codes of a corridor surface.</summary>
    private static object CorridorSurfaceSet(EditContext c, JsonElement p)
    {
        var cor = FindCorridor(c.Civ, c.Tr, NeedStr(p, "corridor"), OpenMode.ForWrite);
        string sname = NeedStr(p, "surface");
        CivilDb.CorridorSurface cs;
        try { cs = cor.CorridorSurfaces[sname]; }
        catch { throw new ArgumentException($"Corridor surface '{sname}' not found on '{cor.Name}'. Use list_corridors."); }
        var done = new List<string>();
        foreach (var code in Has(p, "feature_line_codes") ? StrList(p, "feature_line_codes", 100) : new List<string>())
        {
            cs.AddFeatureLineCode(code);
            done.Add($"breakline code {code}");
        }
        // 0.33: remove codes, add link codes, breakline on / off per link code, style and overhang correction.
        foreach (var code in Has(p, "remove_feature_line_codes") ? StrList(p, "remove_feature_line_codes", 100) : new List<string>())
        {
            if (!cs.RemoveFeatureLineCode(code))
                throw new ArgumentException($"corridor_surface_set: '{cs.Name}' has no feature line code '{code}'. It has: {string.Join(", ", cs.FeatureLineCodes())}.");
            done.Add($"feature line code {code} removed");
        }
        foreach (var code in Has(p, "remove_link_codes") ? StrList(p, "remove_link_codes", 100) : new List<string>())
        {
            if (!cs.RemoveLinkCode(code))
                throw new ArgumentException($"corridor_surface_set: '{cs.Name}' has no link code '{code}'. It has: {string.Join(", ", cs.LinkCodes())}.");
            done.Add($"link code {code} removed");
        }
        foreach (var lc in ArrParam(p, "add_link_codes", 100))
        {
            string code = lc.ValueKind == JsonValueKind.String ? lc.GetString()! : NeedStr(lc, "code");
            bool brk = lc.ValueKind == JsonValueKind.Object && BoolParam(lc, "breakline") == true;
            cs.AddLinkCode(code, brk);
            done.Add($"link code {code}{(brk ? " (breakline)" : "")}");
        }
        if (p.TryGetProperty("link_breaklines", out var lb) && lb.ValueKind == JsonValueKind.Object)
            foreach (var kv in lb.EnumerateObject())
            {
                if (kv.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new ArgumentException("corridor_surface_set: link_breaklines is {link code: true | false}.");
                if (!cs.LinkCodes().Any(x => SameName(x, kv.Name)))
                    throw new ArgumentException($"corridor_surface_set: '{cs.Name}' has no link code '{kv.Name}'. It has: {string.Join(", ", cs.LinkCodes())}.");
                cs.SetLinkCodeAsBreakLine(cs.LinkCodes().First(x => SameName(x, kv.Name)), kv.Value.GetBoolean());
                done.Add($"link code {kv.Name} breakline {(kv.Value.GetBoolean() ? "on" : "off")}");
            }
        if (StrParam(p, "style") is { Length: > 0 } sty)
        {
            cs.SurfaceStyleId = Styles.Id(c.Civ.Styles.SurfaceStyles, sty, "surface style");
            done.Add($"style {sty}");
        }
        if (StrParam(p, "overhang_correction") is { Length: > 0 })
        {
            cs.OverhangCorrection = Choice(p, "overhang_correction", "", "none", "top_links", "bottom_links") switch
            {
                "top_links" => CivilDb.OverhangCorrectionType.TopLinks,
                "bottom_links" => CivilDb.OverhangCorrectionType.BottomLinks,
                _ => CivilDb.OverhangCorrectionType.None,
            };
            done.Add($"overhang correction {cs.OverhangCorrection}");
        }
        foreach (var b in ArrParam(p, "boundaries", 50))
        {
            string bn = NeedStr(b, "name");
            CivilDb.CorridorSurfaceBoundary bd =
                BoolParam(b, "extents") == true ? cs.Boundaries.AddCorridorExtentsBoundary(bn)
                : StrParam(b, "feature_line_code") is { Length: > 0 } code ? cs.Boundaries.Add(bn, code)
                : cs.Boundaries.Add(bn, new Point3dCollection(PtList(b, "points", "boundary", 3, 10000).ToArray()));
            if (Choice(b, "type", "outside", "outside", "inside") == "inside")
                bd.BoundaryType = CivilDb.CorridorSurfaceBoundaryType.InsideBoundary;
            done.Add($"boundary {bn}");
        }
        foreach (var m in ArrParam(p, "masks", 50))
        {
            string mn = NeedStr(m, "name");
            if (StrParam(m, "feature_line_code") is { Length: > 0 } code) cs.Masks.Add(mn, code);
            else cs.Masks.Add(mn, new Point3dCollection(PtList(m, "points", "mask", 3, 10000).ToArray()));
            done.Add($"mask {mn}");
        }
        if (BoolParam(p, "rebuild") ?? true) Rebuild(c, cor);
        return new
        {
            corridor = cor.Name, surface = cs.Name, done, boundaries = cs.Boundaries.Count, masks = cs.Masks.Count,
            linkCodes = Safe(() => cs.LinkCodes().Select(x => new { code = x, breakline = cs.IsLinkCodeAsBreakLine(x) }).ToList()),
            featureLineCodes = Safe(() => cs.FeatureLineCodes().ToList()),
        };
    }

    // ---------------------------------------------------------------- surfaces

    /// <summary>Drawing objects from a TIN surface: contours (interval or given levels), border, watersheds, grid lines.</summary>
    private static object SurfaceExtract(EditContext c, JsonElement p)
    {
        var tin = FindTinForWrite(c.Civ, c.Tr, NeedStr(p, "surface"));
        string what = Choice(p, "what", "", "contours", "contours_at", "major_contours", "minor_contours", "border", "watershed", "gridded");
        var mode = Choice(p, "mode", "plan", "plan", "model") == "model" ? Autodesk.Civil.SurfaceExtractionSettingsType.Model : Autodesk.Civil.SurfaceExtractionSettingsType.Plan;
        var ids = new List<ObjectId>();
        void Take(ObjectIdCollection col) { foreach (ObjectId id in col) ids.Add(id); }
        switch (what)
        {
            case "contours":
                double iv = NeedPositive(p, "interval");
                if (DblParam(p, "low") is double lo && DblParam(p, "high") is double hi) Take(tin.ExtractContours(lo, hi, iv));
                else Take(tin.ExtractContours(iv));
                break;
            case "contours_at":
                foreach (double z in NumList(p, "elevations", 500)) Take(tin.ExtractContoursAt(z));
                break;
            case "major_contours": Take(tin.ExtractMajorContours(mode)); break;
            case "minor_contours": Take(tin.ExtractMinorContours(mode)); break;
            case "border": Take(tin.ExtractBorder(mode)); break;
            case "watershed": Take(tin.ExtractWatershed(mode)); break;
            default: Take(tin.ExtractGridded(mode)); break;
        }
        if (StrParam(p, "layer") is { Length: > 0 })
        {
            var layer = c.Layer(p);
            foreach (var id in ids) ((Entity)c.Tr.GetObject(id, OpenMode.ForWrite)).LayerId = layer;
        }
        var types = ids.GroupBy(DxfOrName).ToDictionary(g => g.Key, g => g.Count());
        return new { surface = tin.Name, what, count = ids.Count, types, handles = ids.Take(200).Select(H).ToList() };
    }

    // ---------------------------------------------------------------- gravity networks

    /// <summary>A curved gravity pipe between two points: radius (with clockwise) or a point it passes through.</summary>
    private static object PipeCurvedAdd(EditContext c, JsonElement p)
    {
        var net = FindPipeNetwork(c.Civ, c.Tr, NeedStr(p, "network"), OpenMode.ForWrite);
        var picker = new GravityParts.Picker(c.Tr, GravityParts.ListFor(c.Civ, c.Db, c.Tr, net, StrParam(p, "parts_list")));
        var part = picker.Pick(CivilDb.DomainType.Pipe, p, "pipe_curved_add");
        var a = NeedPt(p, "start", "pipe_curved_add");
        var b = NeedPt(p, "end", "pipe_curved_add");
        CivilDb.PipeCurveGeometry geom = Has(p, "through")
            ? new CivilDb.PipeCurveGeometry(a, new Point2d(NeedPt(p, "through", "through").X, NeedPt(p, "through", "through").Y), b)
            : new CivilDb.PipeCurveGeometry(a, b, NeedPositive(p, "radius"), BoolParam(p, "clockwise") ?? false, false);
        var id = net.AddCurvePipe(part.FamilyId, part.SizeId, geom, BoolParam(p, "apply_rules") ?? false);
        var pipe = (CivilDb.Pipe)c.Tr.GetObject(id, OpenMode.ForWrite);
        if (StrParam(p, "name") is { Length: > 0 } n) pipe.Name = n;
        foreach (var (key, pos) in new[] { ("start_structure", CivilDb.ConnectorPositionType.Start), ("end_structure", CivilDb.ConnectorPositionType.End) })
            if (StrParam(p, key) is { Length: > 0 } sn)
            {
                ObjectId sid = ObjectId.Null;
                foreach (ObjectId s in net.GetStructureIds())
                    if (SameName(((CivilDb.Structure)c.Tr.GetObject(s, OpenMode.ForRead)).Name, sn)) sid = s;
                if (sid.IsNull) throw new ArgumentException($"pipe_curved_add: structure '{sn}' not found in '{net.Name}'.");
                pipe.ConnectToStructure(pos, sid, true);
            }
        return new
        {
            network = net.Name, pipe = pipe.Name, handle = H(id), part = part.Label, type = pipe.SubEntityType.ToString(),
            length2d = Safe(() => R3(pipe.Length2D)), radius = Safe(() => R3(pipe.Radius)),
        };
    }

    private static List<CivilDb.Part> GravityParts_(EditContext c, CivilDb.Network net, JsonElement p, string op, bool allowAll = true)
    {
        var parts = new List<CivilDb.Part>();
        var names = Has(p, "names") ? StrList(p, "names", 5000).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        if (!allowAll && names == null && !Has(p, "handles"))
            throw new ArgumentException($"{op}: give 'names' or 'handles'. A swap of every pipe AND structure of '{net.Name}' to one part is not done by default.");
        if (Has(p, "handles"))
        {
            var own = new HashSet<ObjectId>(net.GetPipeIds().Cast<ObjectId>().Concat(net.GetStructureIds().Cast<ObjectId>()));
            foreach (var h in StrList(p, "handles", 5000))
            {
                var id = IdFromHandle(c.Db, h);
                if (!own.Contains(id)) throw new ArgumentException($"{op}: {h} is not a part of network '{net.Name}'.");
                parts.Add((CivilDb.Part)c.Tr.GetObject(id, OpenMode.ForWrite));
            }
        }
        else
            foreach (ObjectId id in net.GetPipeIds().Cast<ObjectId>().Concat(net.GetStructureIds().Cast<ObjectId>()))
            {
                var part = (CivilDb.Part)c.Tr.GetObject(id, OpenMode.ForWrite);
                if (names == null || names.Contains(part.Name)) parts.Add(part);
            }
        return parts;
    }

    /// <summary>Swap pipes or structures to another family and size of the parts list.</summary>
    private static object PartSwap(EditContext c, JsonElement p)
    {
        var net = FindPipeNetwork(c.Civ, c.Tr, NeedStr(p, "network"), OpenMode.ForWrite);
        var picker = new GravityParts.Picker(c.Tr, GravityParts.ListFor(c.Civ, c.Db, c.Tr, net, StrParam(p, "parts_list")));
        var parts = GravityParts_(c, net, p, "part_swap", allowAll: false);
        if (parts.Count == 0) throw new ArgumentException("part_swap: no parts matched 'names' / 'handles'.");
        var done = new List<object>();
        foreach (var part in parts)
        {
            var domain = part is CivilDb.Pipe ? CivilDb.DomainType.Pipe : CivilDb.DomainType.Structure;
            var choice = picker.Pick(domain, p, $"part_swap {part.Name}");
            part.SwapPartFamilyAndSize(choice.FamilyId, choice.SizeId);
            done.Add(new { name = part.Name, handle = H(part.ObjectId), part = choice.Label });
        }
        return new { network = net.Name, swapped = done.Count, parts = done };
    }

    /// <summary>Show network parts in every section view of a sample line group (or the section views named).</summary>
    private static object PartsToSectionViews(EditContext c, JsonElement p)
    {
        var net = FindPipeNetwork(c.Civ, c.Tr, NeedStr(p, "network"));
        var al = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"));
        string group = NeedStr(p, "group");
        var g = TryFindSampleLineGroup(c.Tr, al, group) ?? throw new ArgumentException($"Sample line group '{group}' not found on '{al.Name}'.");
        var views = new List<ObjectId>();
        foreach (var sl in AlignmentRead.SampleLines(c.Tr, g))
            foreach (ObjectId v in sl.GetSectionViewIds()) views.Add(v);
        if (views.Count == 0) throw new ArgumentException($"parts_to_section_views: '{g.Name}' has no section views (section_views_create).");
        var parts = GravityParts_(c, net, p, "parts_to_section_views");
        int added = 0;
        foreach (var part in parts)
            foreach (var v in views)
            {
                try { part.AddToSectionView(v); added++; }
                catch (Exception ex) { c.Warn($"{part.Name} in section view {H(v)}: {ex.Message}"); }
            }
        return new { network = net.Name, sectionViews = views.Count, parts = parts.Count, added };
    }

    // ---------------------------------------------------------------- pressure networks

    /// <summary>Bends at plan points (PIs), vertical bends at station/elevation, or merging another run into this one.</summary>
    private static object PressureRunEdit(EditContext c, JsonElement p)
    {
        var net = FindPressureNetwork(c.Civ, c.Tr, NeedStr(p, "network"), OpenMode.ForWrite);
        string runName = NeedStr(p, "run");
        CivilDb.PressurePipeRun? run = null, other = null;
        string? otherName = StrParam(p, "merge");
        foreach (CivilDb.PressurePipeRun r in net.PipeRuns)
        {
            if (SameName(r.Name, runName)) run = r;
            if (otherName != null && SameName(r.Name, otherName)) other = r;
        }
        if (run == null) throw new ArgumentException($"Pipe run '{runName}' not found in '{net.Name}'. Use list_pipe_runs.");
        var bends = new List<string>();
        foreach (var pt in Has(p, "bends") ? PtList(p, "bends", "pressure_run_edit", 1, 500) : new())
            bends.Add(H(run.AddBendByPI(new Point2d(pt.X, pt.Y))));
        var vbends = new List<string>();
        foreach (var e in ArrParam(p, "vertical_bends", 500))
        {
            if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() != 2) throw new ArgumentException("pressure_run_edit: vertical_bends are [station, elevation].");
            vbends.Add(H(run.AddVerticalBendByPVI(e[0].GetDouble(), e[1].GetDouble())));
        }
        // Roadmap #73: remove bends, follow a profile, offset type, break the run.
        int removed = 0, removedV = 0;
        foreach (var pt in Has(p, "remove_bends") ? PtList(p, "remove_bends", "pressure_run_edit remove_bends", 1, 500) : new())
        { run.RemoveBendByPI(new Point2d(pt.X, pt.Y)); removed++; }
        foreach (var e in ArrParam(p, "remove_vertical_bends", 500))
        {
            if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() != 2) throw new ArgumentException("pressure_run_edit: remove_vertical_bends are [station, elevation].");
            run.RemoveVerticalBendByPVI(e[0].GetDouble(), e[1].GetDouble());
            removedV++;
        }
        CivilDb.PressurePipeRunVerticalOffsetType? OffsetType(string key) => StrParam(p, key) switch
        {
            null => null,
            var t when SameName(t, "cut_length") => CivilDb.PressurePipeRunVerticalOffsetType.CutLength,
            var t when SameName(t, "offset_at_bends") => CivilDb.PressurePipeRunVerticalOffsetType.OffsetAtBends,
            var t when SameName(t, "offset_at_fitting") => CivilDb.PressurePipeRunVerticalOffsetType.OffsetAtFitting,
            var t => throw new ArgumentException($"pressure_run_edit: {key} '{t}' is not cut_length, offset_at_bends or offset_at_fitting."),
        };
        string? followed = null;
        if (StrParam(p, "follow_profile") is string profName)
        {
            if (run.AlignmentId.IsNull) throw new ArgumentException($"pressure_run_edit: run '{run.Name}' has no alignment, so it cannot follow a profile.");
            var al = (CivilDb.Alignment)c.Tr.GetObject(run.AlignmentId, OpenMode.ForRead);
            var prof = FindProfile(c.Tr, al, profName);
            double offset = DblParam(p, "offset") ?? 0;
            bool keep = BoolParam(p, "keep_follow") ?? true;
            if (OffsetType("offset_type") is { } ot) run.FollowProfile(prof.ObjectId, ot, offset, keep);
            else run.FollowProfile(prof.ObjectId, offset, keep);
            followed = prof.Name;
        }
        else if (OffsetType("offset_type") is { } only) run.SetVerticalOffsetType(only);
        if (BoolParam(p, "reset_reference_profile") ?? false) run.ResetReferenceProfile();
        if (otherName != null)
        {
            if (other == null) throw new ArgumentException($"Pipe run '{otherName}' not found in '{net.Name}'.");
            run.Merge(other);
        }
        string? brokenInto = null;
        if (Has(p, "break_at"))
        {
            var at = NeedPt(p, "break_at", "pressure_run_edit");
            string newName = StrParam(p, "new_run_name") ?? run.Name + " (2)";
            var second = run.Break(new Point2d(at.X, at.Y), newName)
                         ?? throw new InvalidOperationException("pressure_run_edit: Civil 3D did not break the run.");
            brokenInto = second.Name;
        }
        return new
        {
            network = net.Name, run = run.Name, bends, verticalBends = vbends, merged = otherName,
            bendsRemoved = removed, verticalBendsRemoved = removedV, followsProfile = followed,
            referenceProfile = NameOf(c.Tr, () => run.ReferenceProfileId), verticalOffsetType = Safe(() => run.VerticalOffsetType.ToString()),
            verticalOffset = Safe(() => R3(run.VerticalOffset)), newRun = brokenInto,
        };
    }

    // ---------------------------------------------------------------- section view tables

    /// <summary>A total-volume or material table on every section view of a sample line group, for one material list.</summary>
    /// <summary>
    /// Close objects that Civil 3D left open for write after the transaction ended (see section_volume_tables). An object
    /// that cannot be released is reported, because the drawing cannot be saved while it stays open.
    /// </summary>
    internal static void ReleaseStrayOpens(EditContext c, IEnumerable<ObjectId> ids, string what)
    {
        var db = c.Db;
        bool Readable(ObjectId id)
        {
            try
            {
                using var t = db.TransactionManager.StartOpenCloseTransaction();
                t.GetObject(id, OpenMode.ForRead, true);
                t.Commit();
                return true;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex) when (ex.ErrorStatus == Autodesk.AutoCAD.Runtime.ErrorStatus.WasOpenForWrite) { return false; }
            catch { return true; }   // erased by a rollback, or otherwise not open for write: nothing to release
        }
        foreach (var id in ids)
        {
            if (id.IsNull || Readable(id)) continue;
            for (int attempt = 0; attempt < 3 && !Readable(id); attempt++)
            {
                try
                {
#pragma warning disable 618   // ObjectId.Open: the stray open is not ours, so a transaction cannot reach it
                    var o = id.Open(OpenMode.ForNotify, true);
#pragma warning restore 618
                    try { o.DowngradeOpen(); } catch { /* reports eWasOpenForWrite yet releases the stray write open */ }
                    o.Close();
                }
                catch (Exception ex) { c.Warnings.Add($"{what} {H(id)}: release attempt failed: {ex.Message}"); }
            }
            if (!Readable(id))
                c.Warnings.Add($"{what} {H(id)} is still open for write in Civil 3D: the drawing cannot be saved until Civil 3D is " +
                               "restarted (close it without saving). Run diagnose_save to check.");
        }
    }

    private static object SectionVolumeTables(EditContext c, JsonElement p)
    {
        var al = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"));
        string group = NeedStr(p, "group");
        var g = TryFindSampleLineGroup(c.Tr, al, group) ?? throw new ArgumentException($"Sample line group '{group}' not found on '{al.Name}'.");
        string listName = NeedStr(p, "material_list");
        CivilDb.QTOMaterialList? list = null;
        foreach (CivilDb.QTOMaterialList l in g.MaterialLists) if (SameName(l.Name, listName)) list = l;
        if (list == null) throw new ArgumentException($"Material list '{listName}' not found on '{g.Name}' (material_list_create).");
        var type = Choice(p, "type", "total", "total", "material") == "material" ? CivilDb.VolumeTableType.Material : CivilDb.VolumeTableType.TotalVolume;
        var tables = new List<string>();
        var made = new List<ObjectId>();
        int views = 0;
        foreach (var sl in AlignmentRead.SampleLines(c.Tr, g))
            foreach (ObjectId vid in sl.GetSectionViewIds())
            {
                var sv = (CivilDb.SectionView)c.Tr.GetObject(vid, OpenMode.ForWrite);
                views++;
                var vt = sv.VolumeTables;
                if (DblParam(p, "offset_x") is double ox) vt.OffsetX = ox;
                if (DblParam(p, "offset_y") is double oy) vt.OffsetY = oy;
                try
                {
                    var id = vt.CreateVolumeTable(type, list.Guid);
                    made.Add(id);
                    tables.Add(H(id));
                }
                catch (Exception ex) { c.Warn($"section view {sv.Name}: {ex.Message}"); }
            }
        // Civil 3D 2027 leaves every table made by CreateVolumeTable open for write once the transaction ends (committed
        // or rolled back), and a drawing with an object open for write cannot be saved ("object cannot be saved ... no file
        // was created") and may crash on close. Live test 2026-11-25: opening such a table for notify, asking for
        // DowngradeOpen (which reports eWasOpenForWrite but releases the stray write open) and closing it leaves the table
        // readable and the drawing savable. Done after the transaction, on every path.
        if (made.Count > 0) c.AfterEnd.Add(() => ReleaseStrayOpens(c, made, "volume table"));
        if (views == 0) throw new ArgumentException($"section_volume_tables: '{g.Name}' has no section views (section_views_create).");
        return new { alignment = al.Name, group = g.Name, materialList = list.Name, type = type.ToString(), sectionViews = views, tables = tables.Count,
                     note = "Civil 3D fills the tables when it has computed the material sections." };
    }
}
