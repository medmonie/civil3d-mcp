namespace C3dMcpBridge;

/// <summary>
/// 0.33 surface_set: a surface's build options (maximum triangle length, maximum angle between adjacent TIN lines, elevations
/// excluded below / above, crossing breaklines), auto-rebuild and lock. Each value is read back before / after.
/// </summary>
internal static class SurfaceSetOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["surface_set"] = SurfaceSet;
    }

    /// <summary>A number, or false / null to turn the limit off; absent: unchanged.</summary>
    private static (bool Given, double? Value) Limit(JsonElement p, string name)
    {
        if (!p.TryGetProperty(name, out var v)) return (false, null);
        if (v.ValueKind is JsonValueKind.Null or JsonValueKind.False) return (true, null);
        return (true, Number(v, $"surface_set {name}"));
    }

    private static object SurfaceSet(EditContext c, JsonElement p)
    {
        const string op = "surface_set";
        var s = FindSurface(c.Civ, c.Tr, NeedStr(p, "surface"), OpenMode.ForWrite);
        var rows = new List<object>();
        void Row(string what, object? before, object? after) =>
            rows.Add(new { setting = what, before = before is double b ? Math.Round(b, 6) : before, after = after is double a ? Math.Round(a, 6) : after });

        var bo = s.BuildOptions;
        var (gl, len) = Limit(p, "max_triangle_length");
        if (gl)
        {
            object before = bo.UseMaximumTriangleLength ? bo.MaximumTriangleLength : "off";
            if (len is double L)
            {
                if (!(L > 0)) throw new ArgumentException($"{op}: max_triangle_length must be greater than 0 (false turns it off).");
                bo.MaximumTriangleLength = L;
                bo.UseMaximumTriangleLength = true;
            }
            else bo.UseMaximumTriangleLength = false;
            Row("max_triangle_length", before, bo.UseMaximumTriangleLength ? bo.MaximumTriangleLength : "off");
        }
        var (ga, ang) = Limit(p, "max_angle");
        if (ga)
        {
            // The dialog shows degrees (default 180). Civil 3D's API keeps angles in radians; if this release
            // reports more than a full turn it uses degrees, and the value is written the same way.
            double raw = bo.MaximumAngleBetweenAdjacentTinLines;
            bool apiDegrees = raw > 2 * Math.PI + 0.01;
            object before = bo.UseMaximumAngle ? (apiDegrees ? raw : raw * 180 / Math.PI) : "off";
            if (ang is double deg)
            {
                if (!(deg > 0 && deg <= 180)) throw new ArgumentException($"{op}: max_angle is in degrees, more than 0 and at most 180.");
                bo.MaximumAngleBetweenAdjacentTinLines = apiDegrees ? deg : deg * Math.PI / 180;
                bo.UseMaximumAngle = true;
            }
            else bo.UseMaximumAngle = false;
            double now = bo.MaximumAngleBetweenAdjacentTinLines;
            Row("max_angle (deg)", before, bo.UseMaximumAngle ? (apiDegrees ? now : now * 180 / Math.PI) : "off");
            Row("max_angle as stored by Civil 3D", raw, now);
        }
        var (gb, below) = Limit(p, "exclude_below");
        if (gb)
        {
            object before = bo.ExecludeMinimumElevation ? bo.MinimumElevation : "off";
            if (below is double z) { bo.MinimumElevation = z; bo.ExecludeMinimumElevation = true; } else bo.ExecludeMinimumElevation = false;
            Row("exclude_below", before, bo.ExecludeMinimumElevation ? bo.MinimumElevation : "off");
        }
        var (gu, above) = Limit(p, "exclude_above");
        if (gu)
        {
            object before = bo.ExecludeMaximumElevation ? bo.MaximumElevation : "off";
            if (above is double z) { bo.MaximumElevation = z; bo.ExecludeMaximumElevation = true; } else bo.ExecludeMaximumElevation = false;
            Row("exclude_above", before, bo.ExecludeMaximumElevation ? bo.MaximumElevation : "off");
        }
        if (StrParam(p, "crossing_breaklines") is { Length: > 0 } cb)
        {
            var before = bo.CrossingBreaklinesElevationOption;
            bo.CrossingBreaklinesElevationOption = Choice(p, "crossing_breaklines", "", "first", "last", "average", "none") switch
            {
                "first" => Autodesk.Civil.CrossingBreaklinesElevationType.UseFirst,
                "last" => Autodesk.Civil.CrossingBreaklinesElevationType.UseLast,
                "average" => Autodesk.Civil.CrossingBreaklinesElevationType.UseAverage,
                _ => Autodesk.Civil.CrossingBreaklinesElevationType.UseNone,
            };
            Row("crossing_breaklines", before.ToString(), bo.CrossingBreaklinesElevationOption.ToString());
        }
        if (BoolParam(p, "auto_rebuild") is bool ar) { bool b = s.AutoRebuild; s.AutoRebuild = ar; Row("auto_rebuild", b, s.AutoRebuild); }
        if (BoolParam(p, "lock") is bool lk) { bool b = s.Lock; s.Lock = lk; Row("lock", b, s.Lock); }
        if (rows.Count == 0)
            throw new ArgumentException($"{op}: nothing to set (max_triangle_length, max_angle, exclude_below, exclude_above, crossing_breaklines, auto_rebuild, lock).");

        bool rebuilt = false;
        if ((BoolParam(p, "rebuild") ?? true) && !s.Lock)
        {
            try { s.Rebuild(); rebuilt = true; }
            catch (Exception ex) { c.Warn($"{op}: '{s.Name}' did not rebuild: {ex.Message}"); }
            // Live run 1: the in-transaction rebuild kept the long triangles; build options apply on a rebuild after commit.
            var id = s.ObjectId; string sn = s.Name; var db = c.Db;
            c.AfterCommit.Add(() =>
            {
                using var tr = db.TransactionManager.StartTransaction();
                try { ((CivilDb.Surface)tr.GetObject(id, OpenMode.ForWrite)).Rebuild(); }
                catch (Exception ex) { c.Warn($"{op}: '{sn}' did not rebuild after commit: {ex.Message}"); }
                tr.Commit();
            });
        }
        object? triangles = s is CivilDb.TinSurface tin ? Safe(() => new { visible = tin.GetTriangles(false).Count, all = tin.GetTriangles(true).Count }) : null;
        return new { surface = s.Name, handle = H(s.ObjectId), type = s.GetType().Name, changed = rows, rebuilt, trianglesInTransaction = triangles };
    }
}
