namespace C3dMcpBridge;

/// <summary>Design checks on gravity networks that Civil 3D computes itself (read only).</summary>
internal static class NetworkCheckRead
{
    /// <summary>
    /// Pipe.IsMinCoverViolated / IsMaxCoverViolated: for each pipe, whether its cover to its reference surface goes below
    /// min_cover or above max_cover, with the points where it does and by how much.
    /// </summary>
    public static object NetworkCoverCheck(JsonElement p) => WithRead((db, tr) =>
    {
        const string op = "network_cover_check";
        var net = FindPipeNetwork(Civ, tr, NeedStr(p, "network"));
        double? min = DblParam(p, "min_cover"), max = DblParam(p, "max_cover");
        if (min == null && max == null) throw new ArgumentException($"{op}: give min_cover and / or max_cover (drawing units).");
        int limit = IntParam(p, "limit", 500, 1, 5000);
        var only = Has(p, "pipes") ? NameSet(p, "pipes", 20000) : null;
        var rows = new List<object>();
        int checkedCount = 0, violating = 0, noSurface = 0;
        foreach (ObjectId id in net.GetPipeIds())
        {
            var pipe = (CivilDb.Pipe)tr.GetObject(id, OpenMode.ForRead);
            if (only != null && !only.Contains(pipe.Name) && !only.Contains(H(id))) continue;
            checkedCount++;
            if (pipe.RefSurfaceId.IsNull) { noSurface++; continue; }
            object? Check(double cover, bool isMin)
            {
                Point3d[] pts = Array.Empty<Point3d>(); double[] diffs = Array.Empty<double>(); double[] prms = Array.Empty<double>();
                bool bad;
                try { bad = isMin ? pipe.IsMinCoverViolated(cover, ref pts, ref diffs, ref prms) : pipe.IsMaxCoverViolated(cover, ref pts, ref diffs, ref prms); }
                catch (Exception ex) { return new { error = ex.Message }; }
                if (!bad) return null;
                return new { points = pts.Take(50).Select(P3).ToList(), differences = diffs.Take(50).Select(R3).ToList(), count = pts.Length };
            }
            var under = min is double a ? Check(a, true) : null;
            var over = max is double b ? Check(b, false) : null;
            if (under == null && over == null) continue;
            violating++;
            if (rows.Count < limit)
                rows.Add(new { pipe = pipe.Name, handle = H(id), referenceSurface = NameOf(tr, () => pipe.RefSurfaceId), belowMinCover = under, aboveMaxCover = over });
        }
        return new { network = net.Name, minCover = min, maxCover = max, pipesChecked = checkedCount, violating, withoutReferenceSurface = noSurface,
                     truncated = violating > rows.Count, pipes = rows,
                     note = "Cover as Civil 3D measures it against each pipe's reference surface (Pipe.IsMinCoverViolated / IsMaxCoverViolated)." };
    });
}
