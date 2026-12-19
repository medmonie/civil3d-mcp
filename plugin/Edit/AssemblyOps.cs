using System.Reflection;
using CivilRt = Autodesk.Civil.Runtime;

namespace C3dMcpBridge;

/// <summary>
/// 0.33: assemblies and subassembly parameters. assembly_import brings an assembly from another drawing or a tool catalog
/// (.atc), assembly_edit inserts / replaces / mirrors / removes subassemblies and sets their parameters (lane width, slopes,
/// curb sizes), corridor_overrides_set overrides or clears a subassembly parameter at chosen corridor stations.
/// </summary>
internal static class AssemblyOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["assembly_import"] = AssemblyImport;
        ops["assembly_edit"] = AssemblyEdit;
        ops["corridor_overrides_set"] = CorridorOverridesSet;
    }

    // ---------------------------------------------------------------- shared helpers (also used by the reads)

    /// <summary>The subassemblies of an assembly in group order.</summary>
    internal static List<CivilDb.Subassembly> Subassemblies(Transaction tr, CivilDb.Assembly a, OpenMode mode = OpenMode.ForRead)
    {
        var list = new List<CivilDb.Subassembly>();
        try
        {
            foreach (CivilDb.AssemblyGroup g in a.Groups)
                foreach (ObjectId sid in g.GetSubassemblyIds())
                    list.Add((CivilDb.Subassembly)tr.GetObject(sid, mode));
        }
        catch { /* an empty assembly has no groups */ }
        return list;
    }

    /// <summary>A subassembly of the assembly by name (case-insensitive) or handle.</summary>
    internal static CivilDb.Subassembly Sub(Transaction tr, CivilDb.Assembly a, string nameOrHandle, string op, OpenMode mode = OpenMode.ForWrite)
    {
        var subs = Subassemblies(tr, a);
        var hit = subs.FirstOrDefault(s => SameName(s.Name, nameOrHandle))
                  ?? subs.FirstOrDefault(s => string.Equals(H(s.ObjectId), nameOrHandle, StringComparison.OrdinalIgnoreCase));
        if (hit == null)
            throw new ArgumentException($"{op}: assembly '{a.Name}' has no subassembly '{nameOrHandle}'. It has: " +
                                        $"{string.Join(", ", subs.Select(s => s.Name))}. Use list_assemblies.");
        return mode == OpenMode.ForWrite ? (CivilDb.Subassembly)tr.GetObject(hit.ObjectId, OpenMode.ForWrite) : hit;
    }

    /// <summary>A parameter key, display name or both written loosely ("Width", "width", "Default Slope") compared without
    /// spaces, underscores and case.</summary>
    internal static bool KeyMatch(string? a, string want)
    {
        static string N(string? s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        return N(a) == N(want) && N(want).Length > 0;
    }

    /// <summary>A parameter's display name; stock subassemblies give a resource number ("12409"), resolved to its text.</summary>
    private static string? Display(CivilDb.Subassembly s, Func<string> get)
    {
        string? n = null;
        try { n = get(); } catch { return null; }
        if (n != null && uint.TryParse(n, out uint rid))
            try { var t = s.GetResourceString(rid); if (!string.IsNullOrWhiteSpace(t)) return t; } catch { }
        return n;
    }

    /// <summary>Every parameter of a subassembly: key, display name, type and value.</summary>
    internal static List<object> Parameters(CivilDb.Subassembly s)
    {
        var rows = new List<object>();
        try { foreach (CivilRt.ParamDouble x in s.ParamsDouble) rows.Add(new { key = x.Key, name = Display(s, () => x.DisplayName), type = "double", value = (object)Math.Round(x.Value, 6), readOnly = Safe(() => x.IsReadOnly) }); } catch { }
        try { foreach (CivilRt.ParamLong x in s.ParamsLong) rows.Add(new { key = x.Key, name = Display(s, () => x.DisplayName), type = "long", value = (object)x.Value, readOnly = Safe(() => x.IsReadOnly) }); } catch { }
        try { foreach (CivilRt.ParamBool x in s.ParamsBool) rows.Add(new { key = x.Key, name = Display(s, () => x.DisplayName), type = "bool", value = (object)x.Value, readOnly = Safe(() => x.IsReadOnly) }); } catch { }
        try { foreach (CivilRt.ParamString x in s.ParamsString) rows.Add(new { key = x.Key, name = Display(s, () => x.DisplayName), type = "string", value = (object)x.Value, readOnly = Safe(() => x.IsReadOnly) }); } catch { }
        return rows;
    }

    /// <summary>Set one subassembly parameter, looked up by key or display name in each typed collection.</summary>
    private static object SetParameter(CivilDb.Subassembly s, string key, JsonElement v, string op)
    {
        string what = $"{op}: {s.Name} '{key}'";
        foreach (CivilRt.ParamDouble x in s.ParamsDouble)
            if (KeyMatch(x.Key, key) || KeyMatch(Display(s, () => x.DisplayName), key))
            {
                double before = x.Value;
                x.Value = Number(v, what);
                return new { key = x.Key, before = Math.Round(before, 6), after = Math.Round(x.Value, 6) };
            }
        foreach (CivilRt.ParamLong x in s.ParamsLong)
            if (KeyMatch(x.Key, key) || KeyMatch(Display(s, () => x.DisplayName), key))
            {
                int before = x.Value;
                double d = Number(v, what);
                if (d != Math.Floor(d)) throw new ArgumentException($"{what}: takes a whole number (an option index), not {d}.");
                x.Value = (int)d;
                return new { key = x.Key, before = (object)before, after = (object)x.Value };
            }
        foreach (CivilRt.ParamBool x in s.ParamsBool)
            if (KeyMatch(x.Key, key) || KeyMatch(Display(s, () => x.DisplayName), key))
            {
                if (v.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new ArgumentException($"{what}: takes true or false.");
                bool before = x.Value;
                x.Value = v.GetBoolean();
                return new { key = x.Key, before = (object)before, after = (object)x.Value };
            }
        foreach (CivilRt.ParamString x in s.ParamsString)
            if (KeyMatch(x.Key, key) || KeyMatch(Display(s, () => x.DisplayName), key))
            {
                string before = x.Value;
                x.Value = Text(v);
                return new { key = x.Key, before = (object)before, after = (object)x.Value };
            }
        var keys = Parameters(s).Select(r => (string)r.GetType().GetProperty("key")!.GetValue(r)!).ToList();
        throw new ArgumentException($"{what}: no such parameter. Its parameters: {string.Join(", ", keys)}.");
    }

    private static CivilDb.Subassembly ImportStock(EditContext c, string cls, string name, Point3d at, string op)
    {
        if (!cls.Contains('.')) cls = "Subassembly." + cls;
        ObjectId id;
        try { id = c.Civ.SubassemblyCollection.ImportStockSubassembly(name, cls, at); }
        catch (Exception ex)
        {
            throw new ArgumentException($"{op}: stock subassembly '{cls}' could not be imported ({ex.Message}). Example classes: " +
                "LaneSuperelevationAOR, BasicLane, BasicShoulder, BasicCurbAndGutter, BasicSideSlopeCutDitch, LinkSlopeToSurface.");
        }
        return (CivilDb.Subassembly)c.Tr.GetObject(id, OpenMode.ForWrite);
    }

    /// <summary>The outermost top point of a subassembly on its side: where the next one is attached when built by hand.</summary>
    private static CivilDb.Point OuterPoint(CivilDb.Subassembly s)
    {
        bool left = Safe(() => s.Side) is CivilDb.SubassemblySideType.Left;
        double Out(CivilDb.Point pt) => left ? -pt.Offset : pt.Offset;
        return s.Points.Cast<CivilDb.Point>().OrderByDescending(Out).ThenByDescending(pt => pt.Elevation).First();
    }

    private static object Summary(Transaction tr, CivilDb.Assembly a) => new
    {
        assembly = a.Name, handle = H(a.ObjectId),
        subassemblies = Subassemblies(tr, a).Select(s => new { name = s.Name, handle = H(s.ObjectId), side = Safe(() => s.Side.ToString()) }).ToList(),
    };

    /// <summary>Corridors with a region that uses the assembly.</summary>
    private static List<CivilDb.Corridor> CorridorsUsing(EditContext c, ObjectId assemblyId)
    {
        var list = new List<CivilDb.Corridor>();
        foreach (ObjectId cid in c.Civ.CorridorCollection)
        {
            var cor = (CivilDb.Corridor)c.Tr.GetObject(cid, OpenMode.ForRead);
            bool uses = false;
            try
            {
                foreach (CivilDb.Baseline bl in cor.Baselines)
                    foreach (CivilDb.BaselineRegion rg in bl.BaselineRegions)
                        if (rg.AssemblyId == assemblyId) uses = true;
            }
            catch { }
            if (uses) list.Add((CivilDb.Corridor)c.Tr.GetObject(cid, OpenMode.ForWrite));
        }
        return list;
    }

    /// <summary>
    /// Rebuild a corridor (and its surfaces) after the batch is committed. Live run 1 of 0.33: a rebuild inside the
    /// transaction that changed a subassembly parameter or an applied-subassembly override built the old values; the
    /// next rebuild showed the change. The in-transaction rebuild keeps the corridor current for later operations.
    /// </summary>
    internal static void RebuildAfterCommit(EditContext c, CivilDb.Corridor cor)
    {
        try { cor.Rebuild(); } catch (Exception ex) { c.Warn($"corridor '{cor.Name}' did not rebuild: {ex.Message}"); }
        var id = cor.ObjectId; string name = cor.Name; var db = c.Db;
        c.AfterCommit.Add(() =>
        {
            using (var tr = db.TransactionManager.StartTransaction())
            {
                try { ((CivilDb.Corridor)tr.GetObject(id, OpenMode.ForWrite)).Rebuild(); }
                catch (Exception ex) { c.Warn($"corridor '{name}' did not rebuild after commit: {ex.Message}"); }
                tr.Commit();
            }
        });
        CorridorOps.RebuildCorridorSurfaces(c, cor);
    }

    // ---------------------------------------------------------------- assembly_import

    /// <summary>An assembly from another drawing (.dwg / .dwt, read without opening it) or from a tool catalog (.atc item).</summary>
    private static object AssemblyImport(EditContext c, JsonElement p)
    {
        const string op = "assembly_import";
        string name = NeedStr(p, "name");
        var at = NeedPt(p, "at", op);
        string path = NeedStr(p, "path");
        string ifExists = Choice(p, "if_exists", "error", "error", "skip");
        foreach (ObjectId id in c.Civ.AssemblyCollection)
        {
            var a0 = (CivilDb.Assembly)c.Tr.GetObject(id, OpenMode.ForRead);
            if (!SameName(a0.Name, name)) continue;
            if (ifExists == "skip") return new { assembly = a0.Name, handle = H(id), skipped = "an assembly with this name exists" };
            throw new ArgumentException($"{op}: an assembly named '{a0.Name}' already exists (if_exists: skip keeps it).");
        }
        ObjectId newId;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".atc")
        {
            if (!Path.IsPathFullyQualified(path)) throw new ArgumentException($"{op}: path must be a full path to the .atc file.");
            path = FilePolicy.Read(path, op);
            if (!File.Exists(path)) throw new ArgumentException($"{op}: file not found: {path}");
            string item = NeedStr(p, "item_id");
            try { newId = c.Civ.AssemblyCollection.ImportAssembly(name, path, item, at); }
            catch (Exception ex) { throw new ArgumentException($"{op}: Civil 3D could not import item '{item}' from {Path.GetFileName(path)} ({ex.Message})."); }
        }
        else
        {
            string source = StrParam(p, "source") ?? name;
            using var side = BlockOps.ReadSide(path, op);
            // The source must exist in that drawing: name what it has when it does not.
            var names = new List<string>();
            try
            {
                using var st = side.TransactionManager.StartOpenCloseTransaction();
                var sideCiv = CivilDoc.GetCivilDocument(side);
                foreach (ObjectId id in sideCiv.AssemblyCollection) names.Add(((CivilDb.Assembly)st.GetObject(id, OpenMode.ForRead)).Name);
                st.Commit();
            }
            catch { /* the list is only for the message */ }
            if (names.Count > 0 && !names.Any(n => SameName(n, source)))
                throw new ArgumentException($"{op}: {Path.GetFileName(path)} has no assembly '{source}'. It has: {string.Join(", ", names)}.");
            string exact = names.FirstOrDefault(n => SameName(n, source)) ?? source;
            try { newId = c.Civ.AssemblyCollection.ImportAssembly(name, side, exact, at); }
            catch (Exception ex) { throw new ArgumentException($"{op}: Civil 3D could not import '{exact}' from {Path.GetFileName(path)} ({ex.Message})."); }
        }
        var a = (CivilDb.Assembly)c.Tr.GetObject(newId, OpenMode.ForRead);
        return new { imported = Path.GetFileName(path), summary = Summary(c.Tr, a) };
    }

    // ---------------------------------------------------------------- assembly_edit

    private static object AssemblyEdit(EditContext c, JsonElement p)
    {
        const string op = "assembly_edit";
        var a = FindAssembly(c.Civ, c.Tr, NeedStr(p, "assembly"), OpenMode.ForWrite);
        var done = new List<object>();

        foreach (var r in Has(p, "remove") ? StrList(p, "remove", 50) : new List<string>())
        {
            var s = Sub(c.Tr, a, r, op);
            string n = s.Name;
            s.Erase();
            done.Add(new { removed = n });
        }
        foreach (var r in ArrParam(p, "replace", 50))
        {
            var target = Sub(c.Tr, a, NeedStr(r, "subassembly"), op, OpenMode.ForRead);
            string cls = NeedStr(r, "class");
            var neu = ImportStock(c, cls, StrParam(r, "name") ?? $"{a.Name} - {cls.Split('.').Last()}", a.Location, op);
            // Live run 1: the new subassembly came in on the Right whatever the side of the one it replaced.
            var side = Has(r, "side") ? EnumParam(r, "side", CivilDb.SubassemblySideType.Right) : target.Side;
            try { neu.Side = side; } catch (Exception ex) { c.Warn($"{op}: {neu.Name}: side could not be set: {ex.Message}"); }
            a.ReplaceSubassembly(neu.ObjectId, target.ObjectId);
            done.Add(new { replaced = target.Name, with = neu.Name });
        }
        foreach (var r in ArrParam(p, "insert", 50))
        {
            string cls = NeedStr(r, "class");
            var neu = ImportStock(c, cls, StrParam(r, "name") ?? $"{a.Name} - {cls.Split('.').Last()}", a.Location, op);
            if (Has(r, "side"))
            {
                var side = EnumParam(r, "side", CivilDb.SubassemblySideType.Right);
                try { neu.Side = side; } catch (Exception ex) { c.Warn($"{op}: {neu.Name}: side could not be set: {ex.Message}"); }
            }
            string where;
            if (StrParam(r, "after") is { Length: > 0 } after)
            {
                var t = Sub(c.Tr, a, after, op, OpenMode.ForRead);
                a.InsertSubassemblyAfter(neu.ObjectId, OuterPoint(t));
                where = $"after {t.Name}";
            }
            else if (StrParam(r, "before") is { Length: > 0 } before)
            {
                var t = Sub(c.Tr, a, before, op, OpenMode.ForRead);
                a.InsertSubassemblyBefore(neu.ObjectId, t.ObjectId);
                where = $"before {t.Name}";
            }
            else if (StrParam(r, "attach_to") is { Length: > 0 } to)
            {
                var t = Sub(c.Tr, a, to, op, OpenMode.ForRead);
                a.AddSubassembly(neu.ObjectId, OuterPoint(t));
                where = $"at the outer point of {t.Name}";
            }
            else { a.AddSubassembly(neu.ObjectId); where = "at the baseline"; }
            done.Add(new { inserted = neu.Name, @class = cls, where });
        }
        foreach (var r in Has(p, "mirror") ? StrList(p, "mirror", 50) : new List<string>())
        {
            var s = Sub(c.Tr, a, r, op, OpenMode.ForRead);
            a.MirrorSubassembly(s.ObjectId);
            done.Add(new { mirrored = s.Name });
        }
        foreach (var r in ArrParam(p, "parameters", 100))
        {
            var s = Sub(c.Tr, a, NeedStr(r, "subassembly"), op);
            if (!r.TryGetProperty("values", out var vals) || vals.ValueKind != JsonValueKind.Object)
                throw new ArgumentException($"{op}: parameters items are {{subassembly, values: {{key: value}}}}.");
            var rows = vals.EnumerateObject().Select(kv => SetParameter(s, kv.Name, kv.Value, op)).ToList();
            done.Add(new { subassembly = s.Name, parameters = rows });
        }
        if (done.Count == 0) throw new ArgumentException($"{op}: nothing to do (give remove, replace, insert, mirror or parameters).");

        var rebuilt = new List<string>();
        if (BoolParam(p, "rebuild_corridors") == true)
            foreach (var cor in CorridorsUsing(c, a.ObjectId))
            {
                RebuildAfterCommit(c, cor);
                rebuilt.Add(cor.Name);
            }
        return new { done, rebuiltCorridors = rebuilt, summary = Summary(c.Tr, a) };
    }

    // ---------------------------------------------------------------- per-station overrides

    /// <summary>The frequency stations of a baseline picked by 'stations' (each matched to the nearest within 0.01) or
    /// 'station_range' [start, end].</summary>
    internal static List<double> PickStations(CivilDb.Baseline bl, JsonElement p, string op)
    {
        var all = bl.SortedStations();
        if (all.Length == 0) throw new ArgumentException($"{op}: baseline '{bl.Name}' has no stations (rebuild the corridor).");
        var picked = new List<double>();
        if (Has(p, "station_range"))
        {
            var r = NumList(p, "station_range", 2);
            if (r.Count != 2) throw new ArgumentException($"{op}: station_range is [start, end].");
            double lo = Math.Min(r[0], r[1]), hi = Math.Max(r[0], r[1]);
            picked.AddRange(all.Where(s => s >= lo - 1e-6 && s <= hi + 1e-6));
            if (picked.Count == 0) throw new ArgumentException($"{op}: no frequency station between {lo} and {hi}.");
        }
        foreach (double want in Has(p, "stations") ? NumList(p, "stations", 2000) : new List<double>())
        {
            double near = all.OrderBy(s => Math.Abs(s - want)).First();
            if (Math.Abs(near - want) > 0.01)
                throw new ArgumentException($"{op}: {want} is not a corridor frequency station (nearest {R3(near)}). Add it with " +
                                            "corridor_region_edit add_stations, or use station_range.");
            picked.Add(near);
        }
        if (picked.Count == 0) throw new ArgumentException($"{op}: give stations or station_range.");
        return picked.Distinct().OrderBy(s => s).ToList();
    }

    internal static CivilDb.Baseline Baseline(Transaction tr, CivilDb.Corridor cor, string? name, string op)
    {
        foreach (CivilDb.Baseline b in cor.Baselines)
            if (name == null || SameName(b.Name, name) || SameName((NameOf(tr, () => b.AlignmentId) as string) ?? "", name)) return b;
        throw new ArgumentException($"{op}: corridor '{cor.Name}' has no baseline '{name}'. Use list_corridors.");
    }

    internal static IEnumerable<(CivilDb.AppliedSubassembly Applied, string Name)> AppliedSubs(Transaction tr, CivilDb.AppliedAssembly aa)
    {
        foreach (CivilDb.AppliedSubassembly s in aa.GetAppliedSubassemblies())
        {
            string n = "";
            try { n = ((CivilDb.Subassembly)tr.GetObject(s.SubassemblyId, OpenMode.ForRead)).Name; } catch { }
            yield return (s, n);
        }
    }

    internal static object ParamRow(CivilDb.IAppliedSubassemblyParam x) => new
    {
        key = Safe(() => x.KeyName), name = Safe(() => x.DisplayName), type = Safe(() => x.ValueType.Name),
        value = Safe(() => x.ValueAsObject is double d ? Math.Round(d, 6) : x.ValueAsObject),
        design = Safe(() => x.DesignValueAsObject is double d ? Math.Round(d, 6) : x.DesignValueAsObject),
        overridden = Safe(() => x.IsOverriden),
    };

    private static object ConvertTo(Type t, JsonElement v, string what)
    {
        if (t == typeof(double)) return Number(v, what);
        if (t == typeof(int) || t == typeof(long))
        {
            double d = Number(v, what);
            if (d != Math.Floor(d)) throw new ArgumentException($"{what}: takes a whole number.");
            return t == typeof(int) ? (object)(int)d : (long)d;
        }
        if (t == typeof(bool))
        {
            if (v.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new ArgumentException($"{what}: takes true or false.");
            return v.GetBoolean();
        }
        if (t == typeof(string)) return Text(v);
        throw new ArgumentException($"{what}: a {t.Name} parameter (a target or object) cannot be set here.");
    }

    /// <summary>Override (values) or clear (clear) subassembly parameters at corridor frequency stations.</summary>
    private static object CorridorOverridesSet(EditContext c, JsonElement p)
    {
        const string op = "corridor_overrides_set";
        var cor = FindCorridor(c.Civ, c.Tr, NeedStr(p, "corridor"), OpenMode.ForWrite);
        var bl = Baseline(c.Tr, cor, StrParam(p, "baseline"), op);
        string subName = NeedStr(p, "subassembly");
        var stations = PickStations(bl, p, op);
        JsonElement vals = default;
        bool setting = p.TryGetProperty("values", out vals) && vals.ValueKind == JsonValueKind.Object;
        bool clearAll = p.TryGetProperty("clear", out var cl) && cl.ValueKind == JsonValueKind.True;
        var clearKeys = !clearAll && Has(p, "clear") ? StrList(p, "clear", 100) : new List<string>();
        if (!setting && !clearAll && clearKeys.Count == 0) throw new ArgumentException($"{op}: give values {{key: value}} and/or clear (true or [keys]).");

        var rows = new List<object>();
        foreach (double st in stations)
        {
            var aa = bl.GetAppliedAssemblyAtStation(st);
            var hit = AppliedSubs(c.Tr, aa).Where(x => SameName(x.Name, subName)).ToList();
            if (hit.Count == 0)
                throw new ArgumentException($"{op}: at station {R3(st)} the applied assembly has no subassembly '{subName}'. It has: " +
                                            $"{string.Join(", ", AppliedSubs(c.Tr, aa).Select(x => x.Name).Distinct())}.");
            var asub = hit[0].Applied;
            var prms = asub.Parameters;
            CivilDb.IAppliedSubassemblyParam Find(string key) =>
                prms.FirstOrDefault(x => KeyMatch(Safe(() => x.KeyName) as string, key) || KeyMatch(Safe(() => x.DisplayName) as string, key))
                ?? throw new ArgumentException($"{op}: {subName} has no parameter '{key}'. Its parameters: {string.Join(", ", prms.Select(x => x.KeyName))}.");
            var changed = new List<object>();
            if (clearAll) foreach (var x in prms) { if (Safe(() => x.IsOverriden) is true) { x.ClearOverride(); changed.Add(new { cleared = x.KeyName }); } }
            foreach (var k in clearKeys) { var x = Find(k); x.ClearOverride(); changed.Add(new { cleared = x.KeyName }); }
            if (setting)
                foreach (var kv in vals.EnumerateObject())
                {
                    var x = Find(kv.Name);
                    object value = ConvertTo(x.ValueType, kv.Value, $"{op} {subName} '{kv.Name}'");
                    var pi = x.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)
                             ?? throw new ArgumentException($"{op}: parameter '{x.KeyName}' has no settable value in this release.");
                    object? before = Safe(() => x.ValueAsObject);
                    try { pi.SetValue(x, value); }
                    catch (TargetInvocationException ex) when (ex.InnerException != null)
                    { throw new ArgumentException($"{op}: Civil 3D refused {kv.Name} = {kv.Value} at {R3(st)} ({ex.InnerException.Message})."); }
                    changed.Add(new { key = x.KeyName, before, after = Safe(() => x.ValueAsObject) });
                }
            // Live run 2: the override was stored (read back, overridden) but the corridor rebuild kept the design
            // geometry at that station. Baseline.UpdateStation regenerates one station from its applied assembly, as the
            // section editor's "update corridor" does.
            object? updated = null;
            try { bl.UpdateStation(st); updated = true; }
            catch (Exception ex) { updated = false; c.Warn($"{op}: station {R3(st)} was not updated: {ex.Message}"); }
            rows.Add(new { station = R3(st), changed, updated });
        }
        // A full rebuild is optional: the stations are already updated. The corridor surfaces still need their rebuild.
        bool rebuild = BoolParam(p, "rebuild") ?? false;
        if (rebuild) RebuildAfterCommit(c, cor); else CorridorOps.RebuildCorridorSurfaces(c, cor);
        return new { corridor = cor.Name, baseline = bl.Name, subassembly = subName, stations = rows.Count, rebuilt = rebuild, results = rows };
    }
}
