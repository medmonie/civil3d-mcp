namespace C3dMcpBridge;

/// <summary>
/// Network and sheet items of v0.28 (claude/API_REMAINING_0.27.md, tier 1): per profile view overrides of parts and
/// profiles, profile hatch areas, single labels inside label groups, and the operation history of a surface.
/// </summary>
internal static class SheetNetworkOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["profile_view_overrides_set"] = ProfileViewOverridesSet;
        ops["profile_hatch_set"] = ProfileHatchSet;
        ops["label_group_member_set"] = LabelGroupMemberSet;
        ops["surface_operations_set"] = SurfaceOperationsSet;
    }

    // ---------------------------------------------------------------- profile view overrides

    /// <summary>One override row: what it names, and how to read and change it.</summary>
    private sealed record Row(string Name, string Handle, CivilDb.GraphOverride Override);

    private static IEnumerable<Row> Rows<T>(IEnumerable<T> items, Func<T, string> name, Func<T, ObjectId> id) where T : CivilDb.GraphOverride
    {
        foreach (var o in items)
        {
            string n = "", h = "";
            try { n = name(o); } catch { }
            try { h = H(id(o)); } catch { }
            yield return new Row(n, h, o);
        }
    }

    private static object ApplyRows(EditContext c, JsonElement p, string key, IEnumerable<Row> rows, CivilStyles.StyleCollectionBase? styles, string kind)
    {
        // key: [{names?: [name or handle], draw?: bool, style?: name | "" (back to the part's own style)}]
        var all = rows.ToList();
        var spec = ArrParam(p, key, 200);
        int changed = 0;
        var unknown = new List<string>();
        foreach (var s in spec)
        {
            var names = Has(s, "names") ? StrList(s, "names", 5000) : null;
            if (names != null)
                unknown.AddRange(names.Where(n => !all.Any(r => SameName(r.Name, n) || string.Equals(r.Handle, n, StringComparison.OrdinalIgnoreCase))));
            bool? draw = BoolParam(s, "draw");
            string? style = Has(s, "style") ? (StrParam(s, "style") ?? "") : null;
            if (draw == null && style == null) throw new ArgumentException($"profile_view_overrides_set: {key} entry needs draw and / or style.");
            ObjectId sid = ObjectId.Null;
            if (style is { Length: > 0 })
            {
                if (styles == null) throw new ArgumentException($"profile_view_overrides_set: {kind} take no style override here.");
                sid = Styles.Id(styles, style, kind + " style");
            }
            foreach (var r in all)
            {
                if (names != null && !names.Any(n => SameName(r.Name, n) || string.Equals(r.Handle, n, StringComparison.OrdinalIgnoreCase))) continue;
                if (draw is bool d) r.Override.Draw = d;
                if (style != null)
                {
                    if (style.Length == 0) r.Override.UseOverrideStyle = false;
                    else { r.Override.OverrideStyleId = sid; r.Override.UseOverrideStyle = true; }
                }
                changed++;
            }
        }
        if (unknown.Count > 0)
            throw new ArgumentException($"profile_view_overrides_set: not in this view's {kind} list: {string.Join(", ", unknown.Distinct().Take(20))}. " +
                                        "Use get_profile_view_overrides.");
        return new { kind, changed };
    }

    private static object ProfileViewOverridesSet(EditContext c, JsonElement p)
    {
        const string op = "profile_view_overrides_set";
        var pv = FindProfileView(c.Civ, c.Tr, NeedStr(p, "profile_view"));
        pv.UpgradeOpen();
        var st = c.Civ.Styles;
        var results = new List<object>();
        if (Has(p, "pipes"))
            results.Add(ApplyRows(c, p, "pipes", Rows(pv.PipeOverrides, o => o.PipeName, o => o.PipeId), st.PipeStyles, "pipes"));
        if (Has(p, "structures"))
            results.Add(ApplyRows(c, p, "structures", Rows(pv.StructureOverrides, o => o.StructName, o => o.StructId), st.StructureStyles, "structures"));
#if C3D2024
        if (Has(p, "pressure_pipes") || Has(p, "fittings") || Has(p, "appurtenances"))
            throw new ArgumentException($"{op}: pressure part overrides need Civil 3D 2025 or later (the 2024 API has none).");
#else
        if (Has(p, "pressure_pipes"))
            results.Add(ApplyRows(c, p, "pressure_pipes",
                Rows(CivilDb.ProfileViewPressurePipesExtension.GetPressurePipeOverrides(pv), o => o.PressurePartName, o => o.PressurePartId),
                CivilStyles.StylesRootPressurePipesExtension.GetPressurePipeStyles(st), "pressure pipes"));
        if (Has(p, "fittings"))
            results.Add(ApplyRows(c, p, "fittings",
                Rows(CivilDb.ProfileViewPressurePipesExtension.GetPressureFittingOverrides(pv), o => o.PressurePartName, o => o.PressurePartId),
                CivilStyles.StylesRootPressurePipesExtension.GetPressureFittingStyles(st), "fittings"));
        if (Has(p, "appurtenances"))
            results.Add(ApplyRows(c, p, "appurtenances",
                Rows(CivilDb.ProfileViewPressurePipesExtension.GetPressureAppurtenanceOverrides(pv), o => o.PressurePartName, o => o.PressurePartId),
                CivilStyles.StylesRootPressurePipesExtension.GetPressureAppurtenanceStyles(st), "appurtenances"));
#endif
        if (Has(p, "profiles"))
            results.Add(ApplyRows(c, p, "profiles", Rows(pv.GraphOverrides, o => o.ProfileName, o => o.ProfileId), st.ProfileStyles, "profiles"));
        if (results.Count == 0)
            throw new ArgumentException($"{op}: give pipes, structures, pressure_pipes, fittings, appurtenances and / or profiles.");
        return new
        {
            profileView = pv.Name, overrides = results,
            note = "Read them back with get_profile_view_overrides. A network part set to draw: false leaves the view's override list " +
                   "(Civil 3D drops it); show it again with profile_view_add_parts.",
        };
    }

    // ---------------------------------------------------------------- profile hatch areas

    private static object ProfileHatchSet(EditContext c, JsonElement p)
    {
        const string op = "profile_hatch_set";
        var pv = FindProfileView(c.Civ, c.Tr, NeedStr(p, "profile_view"));
        pv.UpgradeOpen();
        var al = (CivilDb.Alignment)c.Tr.GetObject(pv.AlignmentId, OpenMode.ForRead);
        var areas = pv.HatchAreas;
        var removed = new List<string>();
        var removeNames = Has(p, "remove") ? StrList(p, "remove", 100) : new List<string>();
        if (removeNames.Count > 0)
        {
            // Look the names up by index (enumerating the collection and then removing crashed Civil 3D 2027 natively).
            var existing = new List<string>();
            for (int i = 0; i < areas.Count; i++) existing.Add(areas[i].Name);
            foreach (var n in removeNames)
            {
                var hit = existing.FirstOrDefault(x => SameName(x, n))
                          ?? throw new ArgumentException($"{op}: '{pv.Name}' has no hatch area '{n}'. Its areas: {string.Join(", ", existing)}.");
                pv.HatchAreas.Remove(hit);
                existing.Remove(hit);
                removed.Add(hit);
            }
        }
        var added = new List<object>();
        foreach (var a in ArrParam(p, "add", 50))
        {
            string name = NeedStr(a, "name");
            if (areas.Cast<CivilDb.ProfileHatchArea>().Any(x => SameName(x.Name, name)))
                throw new ArgumentException($"{op}: '{pv.Name}' already has a hatch area '{name}' (remove it first).");
            var upper = FindProfile(c.Tr, al, NeedStr(a, "upper"));
            var lower = FindProfile(c.Tr, al, NeedStr(a, "lower"));
            if (upper.ObjectId == lower.ObjectId) throw new ArgumentException($"{op}: upper and lower are the same profile.");
            var style = Styles.Id(c.Civ.Styles.ShapeStyles, StrParam(a, "shape_style"), "shape style");
            areas.Add(name, upper.ObjectId, lower.ObjectId, style);
            added.Add(new { name, upper = upper.Name, lower = lower.Name, shapeStyle = Styles.NameOf(c.Tr, style) });
        }
        if (added.Count == 0 && removed.Count == 0) throw new ArgumentException($"{op}: give add and / or remove.");
        return new
        {
            profileView = pv.Name, added, removed, hatchAreas = areas.Cast<CivilDb.ProfileHatchArea>().Select(x => x.Name).ToList(),
            note = "The view hatches where the upper profile is above the lower one (e.g. EG above the trench bottom).",
        };
    }

    // ---------------------------------------------------------------- labels inside a label group

    internal static List<int> MemberIndexes(CivilDb.LabelGroup g, JsonElement p, string op)
    {
        int n = (int)g.SubEntityCount;
        if (n == 0) throw new ArgumentException($"{op}: the label group has no labels.");
        var idx = new List<int>();
        if (Has(p, "indexes"))
            foreach (var d in NumList(p, "indexes", 5000))
            {
                int i = (int)d;
                if (i < 0 || i >= n || i != d) throw new ArgumentException($"{op}: index {d} is outside 0 - {n - 1}.");
                idx.Add(i);
            }
        if (OptPt(p, "near", op + " near") is Point3d at)
        {
            int best = -1; double bd = double.MaxValue;
            for (int i = 0; i < n; i++)
            {
                double dd;
                try { dd = g.GetAt((uint)i).LabelLocation.DistanceTo(at); } catch { continue; }
                if (dd < bd) { bd = dd; best = i; }
            }
            if (best < 0) throw new ArgumentException($"{op}: no label location could be read.");
            idx.Add(best);
        }
        if (BoolParam(p, "all") == true) idx.AddRange(Enumerable.Range(0, n));
        if (idx.Count == 0) throw new ArgumentException($"{op}: give indexes (get_label_group), near [x, y] or all: true.");
        return idx.Distinct().ToList();
    }

    private static object LabelGroupMemberSet(EditContext c, JsonElement p)
    {
        const string op = "label_group_member_set";
        string h = NeedStr(p, "handle");
        var obj = c.Tr.GetObject(IdFromHandle(c.Db, h), OpenMode.ForWrite);
        if (obj is not CivilDb.LabelGroup g)
            throw new ArgumentException($"{op}: {h} ({obj.GetType().Name}) is not a label group. A single label: label_set.");
        string[] keys = { "visible", "location", "rotation_deg", "flipped", "reversed", "pinned", "texts", "reset" };
        if (!keys.Any(k => Has(p, k))) throw new ArgumentException($"{op}: give at least one of {string.Join(", ", keys)}.");
        if (BoolParam(p, "pinned") == true && Has(p, "location"))
            throw new ArgumentException($"{op}: pinned: true puts a label back on its anchor, so it cannot be combined with location.");
        var idx = MemberIndexes(g, p, op);
        if (Has(p, "location") && idx.Count > 1) throw new ArgumentException($"{op}: location moves one label; name one index.");
        string reset = Has(p, "reset") ? Choice(p, "reset", "", "all", "location", "properties") : "";
        var texts = ArrParam(p, "texts", 50);
        var rows = new List<object>();
        foreach (int i in idx)
        {
            var m = g.GetAt((uint)i);
            var changed = new List<string>();
            var skipped = new List<string>();
            void Try(string what, bool allowed, Action set)
            {
                if (!allowed) { skipped.Add(what); return; }
                try { set(); changed.Add(what); }
                catch (Exception ex) when (ex.Message.Contains("support", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("pinned", StringComparison.OrdinalIgnoreCase))
                { skipped.Add(what); c.Warn($"{op}: label {i}: {what}: {ex.Message}"); }
            }
            switch (reset)
            {
                case "all": m.Reset(); changed.Add("reset"); break;
                case "location": m.ResetLocation(); changed.Add("reset location"); break;
                case "properties": m.ResetProperties(); changed.Add("reset properties"); break;
            }
            if (BoolParam(p, "visible") is bool v) Try("visible", true, () => m.Visibility = v);
            if (DblParam(p, "rotation_deg") is double rd) Try("rotation", Safe(() => m.CanRotate) is not false, () => m.RotationAngle = Rad(rd));
            if (BoolParam(p, "flipped") is bool fl) Try("flipped", Safe(() => m.AllowsFlipping) is not false, () => m.Flipped = fl);
            if (BoolParam(p, "reversed") is bool rv) Try("reversed", Safe(() => m.AllowsReversing) is not false, () => m.Reversed = rv);
            bool? pin = BoolParam(p, "pinned");
            if (pin == false) Try("pinned", Safe(() => m.AllowsPinning) is not false, () => m.Pinned = false);
            if (OptPt(p, "location", op + " location") is Point3d loc)
            {
                if (Safe(() => m.Pinned) is true) throw new ArgumentException($"{op}: label {i} is pinned; add pinned: false to move it.");
                Try("location", Safe(() => m.AllowsDragging) is not false, () => m.LabelLocation = loc);
            }
            if (pin == true) Try("pinned", Safe(() => m.AllowsPinning) is not false, () => m.Pinned = true);
            if (texts.Count > 0)
            {
                var comps = new Dictionary<string, ObjectId>(StringComparer.OrdinalIgnoreCase);
                foreach (ObjectId cid in m.GetTextComponentIds())
                    if (Styles.ComponentName(c.Tr.GetObject(cid, OpenMode.ForRead)) is string cn && !comps.ContainsKey(cn)) comps[cn] = cid;
                foreach (var t in texts)
                {
                    string comp = NeedStr(t, "component");
                    if (!comps.TryGetValue(comp, out var cid))
                        throw new ArgumentException($"{op}: label {i} has no text component '{comp}'. Its components: {string.Join(", ", comps.Keys)}.");
                    m.SetTextComponentOverride(cid, StrParam(t, "text") ?? "");
                    changed.Add("text " + comp);
                }
            }
            if (skipped.Count > 0 && changed.Count == 0)
                throw new ArgumentException($"{op}: label {i} allows none of: {string.Join(", ", skipped)} (its style fixes them).");
            rows.Add(new
            {
                index = i, changed, notAllowed = skipped.Count > 0 ? skipped : null,
                location = Safe(() => new[] { R3(m.LabelLocation.X), R3(m.LabelLocation.Y) }), visible = Safe(() => m.Visibility),
                pinned = Safe(() => m.Pinned), rotationDeg = Safe(() => R3(m.RotationAngle * 180 / Math.PI)),
            });
        }
        return new { group = h, type = g.GetType().Name, labels = rows.Count <= 100 ? rows : rows.Take(100).ToList(), changedLabels = rows.Count };
    }

    // ---------------------------------------------------------------- surface operation history

    internal static string OperationKind(CivilDb.SurfaceOperation o) => o.GetType().Name.Replace("SurfaceOperation", "");

    private static object SurfaceOperationsSet(EditContext c, JsonElement p)
    {
        const string op = "surface_operations_set";
        var surf = FindSurface(c.Civ, c.Tr, NeedStr(p, "surface"));
        surf.UpgradeOpen();
        var ops = surf.Operations;
        int n = ops.Count;
        int Index(double d, string what)
        {
            int i = (int)d;
            if (i != d || i < 0 || i >= n) throw new ArgumentException($"{op}: {what} index {d} is outside 0 - {n - 1} (get_surface_operations).");
            return i;
        }
        var log = new List<string>();
        // Moves and enabling act on the operation objects; removals go last, highest index first, so indexes stay valid.
        var opsByIndex = Enumerable.Range(0, n).Select(i => ops[i]).ToList();
        foreach (var d in Has(p, "enable") ? NumList(p, "enable", 1000) : new List<double>())
        { var o = opsByIndex[Index(d, "enable")]; o.Enabled = true; log.Add($"enabled {(int)d} {OperationKind(o)}"); }
        foreach (var d in Has(p, "disable") ? NumList(p, "disable", 1000) : new List<double>())
        { var o = opsByIndex[Index(d, "disable")]; o.Enabled = false; log.Add($"disabled {(int)d} {OperationKind(o)}"); }
        foreach (var m in ArrParam(p, "move", 100))
        {
            var o = opsByIndex[Index(NeedDbl(m, "index"), "move")];
            switch (Choice(m, "to", "", "top", "bottom", "up", "down"))
            {
                case "top": o.MoveToTop(); break;
                case "bottom": o.MoveToBottom(); break;
                case "up": o.MoveUp(); break;
                default: o.MoveDown(); break;
            }
            log.Add($"moved {OperationKind(o)} {StrParam(m, "to")}");
        }
        var remove = Has(p, "remove") ? NumList(p, "remove", 1000).Select(d => Index(d, "remove")).Distinct().ToList() : new List<int>();
        if (remove.Count > 0)
        {
            if (BoolParam(p, "confirm") != true)
                throw new ArgumentException($"{op}: removing a definition operation cannot be undone from the history; add confirm: true.");
            foreach (var o in remove.Select(i => opsByIndex[i]).ToList())
            {
                string k = OperationKind(o);
                ops.Remove(o);
                log.Add("removed " + k);
            }
        }
        if (log.Count == 0) throw new ArgumentException($"{op}: give enable, disable, move and / or remove (indexes from get_surface_operations).");
        if (BoolParam(p, "rebuild") ?? true)
        {
            try { surf.Rebuild(); log.Add("rebuilt"); }
            catch (Exception ex) { c.Warn($"{op}: '{surf.Name}' did not rebuild: {ex.Message}"); }
        }
        var now = new List<object>();
        for (int i = 0; i < ops.Count; i++) now.Add(new { index = i, kind = OperationKind(ops[i]), enabled = Safe(() => ops[i].Enabled) });
        return new { surface = surf.Name, done = log, operations = now };
    }
}
