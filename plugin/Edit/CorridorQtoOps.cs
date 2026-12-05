namespace C3dMcpBridge;

/// <summary>
/// Corridor and quantity pack of v0.28 (PHASES phase 3): corridor transitions, feature-line baselines, pay items,
/// quantity reports, section view group upkeep, stacked profile views and superelevation views.
/// </summary>
internal static class CorridorQtoOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["corridor_transitions_set"] = CorridorTransitionsSet;
        ops["corridor_baseline_set"] = CorridorBaselineSet;
        ops["pay_items_set"] = PayItemsSet;
        ops["quantity_report"] = QuantityReport;
        ops["section_view_group_set"] = SectionViewGroupSet;
        ops["profile_views_stacked_create"] = ProfileViewsStackedCreate;
        ops["superelevation_view_create"] = SuperelevationViewCreate;
    }

    private static void Rebuild(EditContext c, CivilDb.Corridor cor)
    {
        try { cor.Rebuild(); }
        catch (Exception ex) { c.Warn($"corridor '{cor.Name}' did not rebuild: {ex.Message}"); }
        CorridorOps.RebuildCorridorSurfaces(c, cor);
    }

    // ---------------------------------------------------------------- corridor transitions

    private static object TransitionValue(JsonElement e, string what) => e.ValueKind switch
    {
        JsonValueKind.Number => e.GetDouble(),
        JsonValueKind.String => e.GetString()!,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new ArgumentException($"corridor_transitions_set: {what} must be a number, text or true/false."),
    };

    private static object CorridorTransitionsSet(EditContext c, JsonElement p)
    {
        const string op = "corridor_transitions_set";
        var cor = FindCorridor(c.Civ, c.Tr, NeedStr(p, "corridor"), OpenMode.ForWrite);
        var bl = ExtraOps.Baseline(cor, StrParam(p, "baseline"));
        var done = new List<string>();

        if (Has(p, "import_csv"))
        {
            string path = NeedFullPath(p, "import_csv", op);
            if (!File.Exists(path)) throw new ArgumentException($"{op}: file not found: {path}");
            int n = bl.ImportTransitions(path);
            done.Add($"imported {n} transition(s) from {Path.GetFileName(path)}");
        }

        var removeNames = Has(p, "remove") ? StrList(p, "remove", 200) : new List<string>();
        var newSets = ArrParam(p, "sets", 100);
        bool replace = BoolParam(p, "replace") ?? false;
        if (newSets.Count > 0 || removeNames.Count > 0 || replace)
        {
            var current = bl.getTransitions() ?? new List<CivilDb.CorridorTransitionSet>();
            var missing = removeNames.Where(n => !current.Any(s => SameName(s.Name, n))).ToList();
            if (missing.Count > 0)
                throw new ArgumentException($"{op}: no transition set {string.Join(", ", missing)} on '{bl.Name}'. Its sets: " +
                                            string.Join(", ", current.Select(s => s.Name)) + ".");
            var keep = replace ? new List<CivilDb.CorridorTransitionSet>()
                               : current.Where(s => !removeNames.Any(n => SameName(s.Name, n))).ToList();
            foreach (var r in removeNames) done.Add("removed set " + r);
            // 'replace' alone (drop every set) did its work and was then refused as "give sets, remove, ...".
            if (replace && current.Count > 0) done.Add($"dropped {current.Count} existing set(s)");
            foreach (var s in newSets)
            {
                string name = NeedStr(s, "name");
                if (keep.Any(k => SameName(k.Name, name)))
                    throw new ArgumentException($"{op}: '{bl.Name}' already has a transition set '{name}' (remove it in the same call, or replace: true).");
                var region = StrParam(s, "region") is { Length: > 0 } rn ? ExtraOps.Region(bl, rn) : bl.BaselineRegions[0];
                string sub = NeedStr(s, "subassembly");
                var nameType = Choice(s, "name_type", "subassembly_name", "subassembly_name", "class_name") == "class_name"
                    ? CivilDb.CorridorTransitionNameType.ClassName : CivilDb.CorridorTransitionNameType.SubassemblyName;
                CivilDb.CorridorTransitionSet set = Has(s, "side")
                    ? new CivilDb.CorridorTransitionSet(name, region, sub, nameType,
                        Choice(s, "side", "", "left", "right") == "left" ? CivilDb.SubassemblySideType.Left : CivilDb.SubassemblySideType.Right)
                    : new CivilDb.CorridorTransitionSet(name, region, sub, nameType);
                if (StrParam(s, "comment") is { } cm) set.Comment = cm;
                if (BoolParam(s, "station_locked") is bool sl) set.StationLocked = sl;
                var rows = ArrParam(s, "transitions", 200);
                if (rows.Count == 0) throw new ArgumentException($"{op}: set '{name}' needs transitions: [{{parameter, start_value, end_value, ...}}].");
                foreach (var t in rows)
                {
                    var tr = set.AddTransition(NeedStr(t, "parameter"));
                    if (Has(t, "type"))
                        tr.TransitionType = Choice(t, "type", "", "linear", "bay_taper", "cubic_in", "cubic_out", "parabolic_in", "parabolic_out", "reverse_parabolic") switch
                        {
                            "bay_taper" => CivilDb.CorridorTransitionType.BayTaper,
                            "cubic_in" => CivilDb.CorridorTransitionType.CubicIn,
                            "cubic_out" => CivilDb.CorridorTransitionType.CubicOut,
                            "parabolic_in" => CivilDb.CorridorTransitionType.ParabolicIn,
                            "parabolic_out" => CivilDb.CorridorTransitionType.ParabolicOut,
                            "reverse_parabolic" => CivilDb.CorridorTransitionType.ReverseParabolic,
                            _ => CivilDb.CorridorTransitionType.Linear,
                        };
                    double? s0 = DblParam(t, "start_station"), s1 = DblParam(t, "end_station");
                    if (s0 is double a && s1 is double b && b <= a)
                        throw new ArgumentException($"{op}: set '{name}', {tr.ParameterName}: end_station must be after start_station.");
                    if (s0 is double ss) tr.StartStation = ss;
                    if (s1 is double es) tr.EndStation = es;
                    if (!Has(t, "start_value") || !Has(t, "end_value"))
                        throw new ArgumentException($"{op}: set '{name}', {tr.ParameterName}: give start_value and end_value.");
                    tr.StartValue = TransitionValue(t.GetProperty("start_value"), "start_value");
                    tr.EndValue = TransitionValue(t.GetProperty("end_value"), "end_value");
                }
                keep.Add(set);
                done.Add($"set {name}: {rows.Count} transition(s) on {sub} in {region.Name}");
            }
            bl.SetTransitions(keep);
        }

        bool changed = done.Count > 0;
        if (Has(p, "export_csv"))
        {
            string path = NeedFullPath(p, "export_csv", op, write: true);
            if (!path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"{op}: export_csv must end in .csv.");
            DocumentOps.CheckWritable(p, op, path);   // the folder exists; an existing file needs overwrite: true
            // Written after the commit, like points_export: a dry run or a batch that rolls back must leave no file (the
            // receipt says "nothing was changed"), and the file then holds the transitions the drawing ends up with.
            var corId = cor.ObjectId;
            string baseline = bl.Name;
            var db = c.Db;
            c.AfterCommit.Add(() =>
            {
                using var tr = db.TransactionManager.StartTransaction();
                var again = (CivilDb.Corridor)tr.GetObject(corId, OpenMode.ForRead);
                ExtraOps.Baseline(again, baseline).ExportTransitions(path);
                tr.Commit();
                if (!File.Exists(path)) throw new InvalidOperationException($"{op}: Civil 3D wrote no file to {path}.");
            });
            done.Add("export to " + path + " (written after the edit commits)");
        }
        if (done.Count == 0) throw new ArgumentException($"{op}: give sets, remove, replace, import_csv and / or export_csv.");
        if ((BoolParam(p, "rebuild") ?? true) && changed) Rebuild(c, cor);
        var now = (bl.getTransitions() ?? new List<CivilDb.CorridorTransitionSet>())
            .Select(s => new { name = s.Name, subassembly = s.SubassemblyName, transitions = s.TransitionCount }).ToList();
        return new { corridor = cor.Name, baseline = bl.Name, done, transitionSets = now };
    }

    // ---------------------------------------------------------------- feature line baselines

    private static object CorridorBaselineSet(EditContext c, JsonElement p)
    {
        const string op = "corridor_baseline_set";
        var cor = FindCorridor(c.Civ, c.Tr, NeedStr(p, "corridor"), OpenMode.ForWrite);
        var bl = ExtraOps.Baseline(cor, StrParam(p, "baseline"));
        string h = NeedStr(p, "feature_line");
        var id = IdFromHandle(c.Db, h);
        var obj = c.Tr.GetObject(id, OpenMode.ForRead);
        if (obj is not CivilDb.FeatureLine fl)
            throw new ArgumentException($"{op}: {h} ({obj.GetType().Name}) is not a grading feature line.");
        bool wasFl = Safe(() => bl.IsFeatureLineBased()) is true;
        bl.SetFeatureLine(id);
        if (BoolParam(p, "rebuild") ?? true) Rebuild(c, cor);
        return new
        {
            corridor = cor.Name, baseline = bl.Name, featureLine = Safe(() => fl.Name) ?? h, wasFeatureLineBased = wasFl,
            featureLineBased = Safe(() => bl.IsFeatureLineBased()),
            note = "The baseline now follows the feature line's plan and elevations; its regions keep their assemblies.",
        };
    }

    // ---------------------------------------------------------------- pay items

    private static object PayItemsSet(EditContext c, JsonElement p)
    {
        const string op = "pay_items_set";
        var done = new List<string>();
        if (Has(p, "pay_item_file"))
        {
            var f = p.GetProperty("pay_item_file");
            string path = NeedFullPath(f, "path", op);
            if (!File.Exists(path)) throw new ArgumentException($"{op}: pay item file not found: {path}");
            var fmt = Choice(f, "format", "csv", "csv", "transxml", "florida_dot", "takeoff_template") switch
            {
                "transxml" => CivilDb.PayItemFileFormat.TransXml,
                "florida_dot" => CivilDb.PayItemFileFormat.FloridaDOT,
                "takeoff_template" => CivilDb.PayItemFileFormat.AutodeskTakeoffTemplate,
                _ => CivilDb.PayItemFileFormat.CommaSeparated,
            };
            string cat = "";
            if (Has(f, "categorization"))
            {
                cat = NeedFullPath(f, "categorization", op);
                if (!File.Exists(cat)) throw new ArgumentException($"{op}: categorization file not found: {cat}");
            }
            if (!CivilDb.QTOUtility.OpenPayItemFile(fmt, path, cat))
                throw new ArgumentException($"{op}: Civil 3D did not accept {Path.GetFileName(path)} as a {fmt} pay item file.");
            done.Add($"pay item file {Path.GetFileName(path)} ({fmt})");
        }

        var handles = Has(p, "handles") ? StrList(p, "handles", 2000) : new List<string>();
        var add = Has(p, "add") ? StrList(p, "add", 200) : new List<string>();
        var remove = Has(p, "remove") ? StrList(p, "remove", 200) : new List<string>();
        bool clear = BoolParam(p, "clear") == true;
        if (handles.Count > 0 && add.Count + remove.Count == 0 && !clear)
            throw new ArgumentException($"{op}: handles need add, remove and / or clear: true.");
        if (handles.Count == 0 && (add.Count + remove.Count > 0 || clear) && !Has(p, "corridor_codes"))
            throw new ArgumentException($"{op}: add / remove / clear act on handles.");
        var rows = new List<object>();
        foreach (var h in handles)
        {
            var id = IdFromHandle(c.Db, h);
            c.Tr.GetObject(id, OpenMode.ForWrite);
            if (clear) CivilDb.QTOUtility.DeleteAllPayItemsIds(id);
            if (remove.Count > 0)
            {
                var sc = new System.Collections.Specialized.StringCollection();
                sc.AddRange(remove.ToArray());
                CivilDb.QTOUtility.DeletePayItemIds(id, sc);
            }
            var have = CivilDb.QTOUtility.GetPayItemIds(id).Cast<string>().ToList();
            foreach (var a in add.Where(a => !have.Contains(a, StringComparer.OrdinalIgnoreCase)))
                CivilDb.QTOUtility.AddPayItemId(id, a);
            rows.Add(new { handle = h, payItems = CivilDb.QTOUtility.GetPayItemIds(id).Cast<string>().ToList() });
        }
        if (rows.Count > 0) done.Add($"{rows.Count} object(s)");

        // Corridor feature-line codes carry their own pay items (every feature line of that code).
        var codes = new List<object>();
        foreach (var e in ArrParam(p, "corridor_codes", 200))
        {
            var cor = FindCorridor(c.Civ, c.Tr, NeedStr(e, "corridor"), OpenMode.ForWrite);
            string code = NeedStr(e, "code");
            CivilDb.FeatureLineCodeInfo? info = null;
            foreach (CivilDb.FeatureLineCodeInfo f in cor.FeatureLineCodeInfos)
                if (SameName(f.CodeName, code)) { info = f; break; }
            if (info == null) throw new ArgumentException($"{op}: corridor '{cor.Name}' has no feature line code '{code}' (get_corridor_codes).");
            var items = StrList(e, "pay_items", 200);
            try { info.PayItems = items.ToArray(); }
            catch (Exception ex) when (ex.Message.Contains("pay item", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"{op}: Civil 3D accepts only pay item ids of the open pay item file on corridor codes " +
                                            $"({ex.Message}). Open one first with pay_item_file; file now: '{Safe(() => CivilDb.QTOUtility.PayItemFilePath)}'.");
            }
            codes.Add(new { corridor = cor.Name, code = info.CodeName, payItems = Safe(() => info.PayItems) });
        }
        if (codes.Count > 0) done.Add($"{codes.Count} corridor code(s)");
        if (done.Count == 0) throw new ArgumentException($"{op}: give pay_item_file, handles with add / remove / clear, and / or corridor_codes.");
        return new
        {
            done, objects = rows, corridorCodes = codes,
            payItemFile = Safe(() => CivilDb.QTOUtility.PayItemFilePath),
            note = "Pay item ids on objects are stored as given; on corridor codes Civil 3D accepts only ids of the open pay item file.",
        };
    }

    // ---------------------------------------------------------------- material quantity report

    private static readonly string[] ReportExtensions = { ".html", ".htm", ".xml", ".txt", ".csv" };

    private static object QuantityReport(EditContext c, JsonElement p)
    {
        const string op = "quantity_report";
        var al = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"));
        string group = NeedStr(p, "group");
        var g = TryFindSampleLineGroup(c.Tr, al, group)
                ?? throw new ArgumentException($"Sample line group '{group}' not found on alignment '{al.Name}'. Use list_sample_lines.");
        var names = new List<string>();
        foreach (CivilDb.QTOMaterialList l in g.MaterialLists) names.Add(l.Name);
        if (names.Count == 0) throw new ArgumentException($"{op}: '{g.Name}' has no material list (material_list_create first).");
        string list = StrParam(p, "material_list") ?? names[0];
        var hit = names.FirstOrDefault(n => SameName(n, list))
                  ?? throw new ArgumentException($"{op}: '{g.Name}' has no material list '{list}'. Its lists: {string.Join(", ", names)}.");
        string path = NeedFullPath(p, "path", op, write: true);
        // A report is text shaped by the stylesheet: only report formats, so it can never replace a drawing or a workbook.
        if (!ReportExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException($"{op}: the report must end in {string.Join(", ", ReportExtensions)}.");
        DocumentOps.CheckWritable(p, op, path);   // the folder exists; an existing file needs overwrite: true
        string sheet = NeedFullPath(p, "stylesheet", op);
        if (!File.Exists(sheet) || !sheet.EndsWith(".xsl", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"{op}: stylesheet must be an existing .xsl file (Civil 3D's are under ...\\Data\\Reports\\xsl or the QTO folder): {sheet}");
        // Written after the commit, like points_export: a dry run or a batch that rolls back must leave no file.
        var groupId = g.ObjectId;
        c.AfterCommit.Add(() =>
        {
            CivilDb.SampleLineGroup.ReportQuantities(groupId, hit, path, sheet);
            if (!File.Exists(path))
                throw new InvalidOperationException($"{op}: Civil 3D wrote no report to {path}. Check the stylesheet and that the material list has been computed.");
        });
        return new { alignment = al.Name, group = g.Name, materialList = hit, report = path, note = "Written after the edit commits." };
    }

    // ---------------------------------------------------------------- section view groups

    private static object SectionViewGroupSet(EditContext c, JsonElement p)
    {
        const string op = "section_view_group_set";
        var al = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"));
        string group = NeedStr(p, "group");
        var g = TryFindSampleLineGroup(c.Tr, al, group, OpenMode.ForWrite)
                ?? throw new ArgumentException($"Sample line group '{group}' not found on alignment '{al.Name}'. Use list_sample_lines.");
        var done = new List<string>();
        if (OptPt(p, "create_at", op + " create_at") is Point3d at)
        {
            var made = g.SectionViewGroups.Add(at);
            done.Add($"created group {made.Name} ({Safe(() => made.GetSectionViewIds().Count)} views)");
        }
        var groups = g.SectionViewGroups.Cast<CivilDb.SectionViewGroup>().ToList();
        if (groups.Count == 0)
            throw new ArgumentException($"{op}: '{g.Name}' has no section view group. section_views_create places single views without a " +
                                        "group; give create_at: [x, y] to make a group of every sample line.");
        CivilDb.SectionViewGroup svg;
        string? want = StrParam(p, "section_view_group");
        if (want == null) svg = groups[^1];
        else svg = groups.FirstOrDefault(x => SameName(x.Name, want))
                   ?? throw new ArgumentException($"{op}: no section view group '{want}' on '{g.Name}'. Its groups: {string.Join(", ", groups.Select(x => x.Name))}.");
        if (StrParam(p, "plot_style") is { Length: > 0 } ps)
        {
            svg.PlotStyleId = Styles.Id(c.Civ.Styles.GroupPlotStyles, ps, "group plot style");
            done.Add("plot style " + ps);
        }
        foreach (var l in ArrParam(p, "label_sets", 50))
        {
            string src = NeedStr(l, "source");
            CivilDb.SectionSource? source = null;
            var all = new List<string>();
            foreach (CivilDb.SectionSource s in g.GetSectionSources())
            {
                all.Add(s.SourceName);
                if (SameName(s.SourceName, src)) source = s;
            }
            if (source == null) throw new ArgumentException($"{op}: '{src}' is not a section source of '{g.Name}'. Sources: {string.Join(", ", all)}.");
            var set = Styles.Id(c.Civ.Styles.LabelSetStyles.SectionLabelSetStyles, StrParam(l, "label_set"), "section label set");
            svg.ImportLabelSetForSectionsInGroup(source, set);
            done.Add($"label set {Styles.NameOf(c.Tr, set)} on {source.SourceName}");
        }
        if (BoolParam(p, "update_layout") == true || done.Any(d => d.StartsWith("plot style")))
        {
            svg.UpdateLayout();
            done.Add("layout updated");
        }
        if (done.Count == 0) throw new ArgumentException($"{op}: give create_at, plot_style, label_sets and / or update_layout: true.");
        return new
        {
            alignment = al.Name, group = g.Name, sectionViewGroup = svg.Name, done,
            plotStyle = Styles.NameOf(c.Tr, svg.PlotStyleId), views = Safe(() => svg.GetSectionViewIds().Count),
        };
    }

    // ---------------------------------------------------------------- stacked profile views

    private static object ProfileViewsStackedCreate(EditContext c, JsonElement p)
    {
        const string op = "profile_views_stacked_create";
        var al = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"));
        var at = NeedPt(p, "at", op);
        int views = WholeParam(p, "views", 3, 2, 10);
        var pvs = c.Civ.Styles.ProfileViewStyles;
        var top = Styles.Id(pvs, StrParam(p, "top_style"), "profile view style");
        var mid = Styles.Id(pvs, StrParam(p, "middle_style") ?? StrParam(p, "top_style"), "profile view style");
        var bot = Styles.Id(pvs, StrParam(p, "bottom_style") ?? StrParam(p, "top_style"), "profile view style");
        var opts = new CivilDb.StackedProfileViewsCreationOptions(top, mid, bot) { NumberOfViews = views };
        if (DblParam(p, "gap") is double gap)
        {
            if (gap < 0) throw new ArgumentException($"{op}: gap cannot be negative.");
            opts.GapBetweenViews = gap;
        }
        var band = AlignmentOps.BandSetFor(c, StrParam(p, "band_set"));
        var ids = StrParam(p, "name") is { Length: > 0 } name
            ? CivilDb.ProfileView.Create(al.ObjectId, at, name, band, opts)
            : CivilDb.ProfileView.Create(al.ObjectId, at, opts);
        var made = new List<object>();
        foreach (ObjectId id in ids)
        {
            var pv = (CivilDb.ProfileView)c.Tr.GetObject(id, OpenMode.ForRead);
            made.Add(new { name = pv.Name, handle = H(id), style = Styles.NameOf(c.Tr, pv.StyleId) });
        }
        return new
        {
            alignment = al.Name, views = made,
            note = "Stacked views share stations; show each profile in the view you want with profile_view_set / profile_view_overrides_set.",
        };
    }

    // ---------------------------------------------------------------- superelevation views

    private static object SuperelevationViewCreate(EditContext c, JsonElement p)
    {
        const string op = "superelevation_view_create";
        var al = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"));
        var at = NeedPt(p, "at", op);
        string name = StrParam(p, "name") ?? al.Name + " - Superelevation";
        string? layer = StrParam(p, "layer");
        if (layer != null) StyleEditOps.EnsureLayer(c, layer);
        ObjectId id;
        try
        {
            id = CivilDb.SuperelevationView.Create(al.ObjectId, name, StrParam(p, "description") ?? "", layer != null, layer ?? "", layer ?? "", at);
        }
        catch (Exception ex)
        {
            throw new ArgumentException($"{op}: Civil 3D refused ({ex.Message}).");
        }
        var v = (CivilDb.SuperelevationView)c.Tr.GetObject(id, OpenMode.ForWrite);
        if (StrParam(p, "style") is { Length: > 0 } st) v.StyleId = Styles.Id(c.Civ.Styles.SuperelevationViewStyles, st, "superelevation view style");
        return new { alignment = al.Name, handle = H(id), name = Safe(() => v.Name), layer = Safe(() => v.Layer), style = Safe(() => Styles.NameOf(c.Tr, v.StyleId)) };
    }
}
