namespace C3dMcpBridge;

/// <summary>Corridors and assemblies (read only).</summary>
internal static class CorridorRead
{
    public static object ListCorridors(JsonElement p) => WithRead((db, tr) =>
    {
        var rows = new List<object>();
        foreach (ObjectId id in Civ.CorridorCollection)
        {
            var c = (CivilDb.Corridor)tr.GetObject(id, OpenMode.ForRead);
            var baselines = c.Baselines.Select(b => Baseline(tr, b)).ToList();
            var surfaces = new List<object?>();
            try { foreach (CivilDb.CorridorSurface cs in c.CorridorSurfaces) surfaces.Add(Safe(() => cs.Name)); } catch { /* none */ }
            rows.Add(new
            {
                name = c.Name,
                handle = H(id),
                description = c.Description,
                outOfDate = Safe(() => c.IsOutOfDate),
                baselineCount = baselines.Count,
                baselines,
                corridorSurfaces = surfaces,
            });
        }
        return new { count = rows.Count, corridors = rows };
    });

    private static object Baseline(Transaction tr, CivilDb.Baseline b)
    {
        var regions = new List<object>();
        try
        {
            foreach (CivilDb.BaselineRegion r in b.BaselineRegions)
                regions.Add(new
                {
                    name = Safe(() => r.Name), startStation = Safe(() => R3(r.StartStation)), endStation = Safe(() => R3(r.EndStation)),
                    assembly = NameOf(tr, () => r.AssemblyId),
                });
        }
        catch { /* baseline without readable regions */ }
        return new
        {
            name = Safe(() => b.Name),
            alignment = NameOf(tr, () => b.AlignmentId),
            profile = NameOf(tr, () => b.ProfileId),
            regionCount = regions.Count, regions,
        };
    }

    public static object ListAssemblies(JsonElement p) => WithRead((db, tr) =>
    {
        // 0.33: parameters: true adds each subassembly's parameters (key, name, type, value); assembly filters by name.
        bool withParams = BoolParam(p, "parameters") == true;
        string? only = StrParam(p, "assembly");
        var rows = new List<object>();
        foreach (ObjectId id in Civ.AssemblyCollection)
        {
            var a = (CivilDb.Assembly)tr.GetObject(id, OpenMode.ForRead);
            if (only != null && !SameName(a.Name, only)) continue;
            var subs = new List<object?>();
            foreach (var s in AssemblyOps.Subassemblies(tr, a))
            {
                if (!withParams) { subs.Add(Safe(() => $"{s.Name} ({s.Side})")); continue; }
                subs.Add(new { name = s.Name, handle = H(s.ObjectId), side = Safe(() => s.Side.ToString()), parameters = AssemblyOps.Parameters(s) });
            }
            rows.Add(new { name = a.Name, handle = H(id), type = Safe(() => a.Type.ToString()), location = Safe(() => P3(a.Location)), subassemblies = subs });
        }
        if (only != null && rows.Count == 0) throw new ArgumentException($"list_assemblies: no assembly '{only}'.");
        return new { count = rows.Count, assemblies = rows };
    });

    /// <summary>0.33: subassembly parameters as applied at a corridor station (value, design value, overridden).</summary>
    public static object GetCorridorParameters(JsonElement p) => WithRead((db, tr) =>
    {
        const string op = "get_corridor_parameters";
        var cor = FindCorridor(Civ, tr, NeedStr(p, "corridor"));
        var bl = AssemblyOps.Baseline(tr, cor, StrParam(p, "baseline"), op);
        var stations = bl.SortedStations();
        if (stations.Length == 0) throw new ArgumentException($"{op}: baseline '{bl.Name}' has no stations (rebuild the corridor).");
        double want = NeedDbl(p, "station");
        double used = stations.OrderBy(s => Math.Abs(s - want)).First();
        string? only = StrParam(p, "subassembly");
        bool overriddenOnly = BoolParam(p, "overridden_only") == true;
        var aa = bl.GetAppliedAssemblyAtStation(used);
        var subs = new List<object>();
        foreach (var (asub, name) in AssemblyOps.AppliedSubs(tr, aa))
        {
            if (only != null && !SameName(name, only)) continue;
            var prms = asub.Parameters.Where(x => !overriddenOnly || Safe(() => x.IsOverriden) is true).Select(AssemblyOps.ParamRow).ToList();
            subs.Add(new { subassembly = name, parameters = prms });
        }
        return new { corridor = cor.Name, baseline = bl.Name, station = R3(used), requested = want, subassemblies = subs };
    });
}
