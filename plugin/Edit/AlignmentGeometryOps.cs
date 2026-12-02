namespace C3dMcpBridge;

/// <summary>
/// alignment_geometry_edit (v0.27): change the horizontal geometry of an existing alignment through its PIs - move a
/// PI, change or remove the curve (radius, spirals) at a PI, insert or delete a PI, or replace all PIs. The alignment
/// object is kept (same name, handle, profiles, profile views, sample lines, labels); its geometry is rebuilt as fixed
/// tangents with free curves, the way alignment_create builds it. The starting station is kept.
/// Works on tangent-curve-tangent alignments (curves with optional spirals between tangents). Offset and connected
/// (curb return) alignments follow their parents and are refused.
/// </summary>
internal static class AlignmentGeometryOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["alignment_geometry_edit"] = AlignmentGeometryEdit;
    }

    internal sealed class Curve
    {
        public double Radius;
        public double SpiralIn;
        public double SpiralOut;
        public object Out() => new { radius = R3(Radius), spiralIn = R3(SpiralIn), spiralOut = R3(SpiralOut) };
    }

    /// <summary>The PI model of an alignment: PIs (start, interior, end) and the curve at each interior PI (null = none).</summary>
    internal sealed class PiModel
    {
        public List<Point2d> Pis = new();
        public List<Curve?> Curves = new();   // one per PI; first and last are always null
        public Autodesk.Civil.SpiralType SpiralType = Autodesk.Civil.SpiralType.Clothoid;

        public object Out() => Pis.Select((q, i) => new
        {
            pi = i + 1, at = new[] { R3(q.X), R3(q.Y) }, curve = Curves[i]?.Out(),
        }).ToList();
    }

    private static Point2d Intersect(Point2d a1, Point2d a2, Point2d b1, Point2d b2)
    {
        var d1 = a2 - a1; var d2 = b2 - b1;
        double cross = d1.X * d2.Y - d1.Y * d2.X;
        if (Math.Abs(cross) < 1e-12 * d1.Length * d2.Length) return a2;   // parallel / collinear tangents
        var w = b1 - a1;
        double t = (w.X * d2.Y - w.Y * d2.X) / cross;
        return a1 + d1 * t;
    }

    /// <summary>Read the PIs and curves of a tangent-curve-tangent alignment.</summary>
    internal static PiModel Read(CivilDb.Alignment al)
    {
        var subs = new List<CivilDb.AlignmentSubEntity>();
        for (int i = 0; i < al.Entities.Count; i++)
        {
            var ent = al.Entities.GetEntityByOrder(i);
            for (int k = 0; k < ent.SubEntityCount; k++) subs.Add(ent[k]);
        }
        if (subs.Count == 0) throw new ArgumentException($"alignment_geometry_edit: '{al.Name}' has no geometry.");
        string Unsupported(string why) =>
            $"alignment_geometry_edit: '{al.Name}' {why}. Only tangent - curve - tangent layouts (curves with optional spirals between " +
            "tangents) can be edited by PI; use replace (points) to redefine it, or edit it in Civil 3D.";

        var model = new PiModel();
        var tangents = new List<(Point2d s, Point2d e)>();
        var runs = new List<List<CivilDb.AlignmentSubEntity>>();
        var run = new List<CivilDb.AlignmentSubEntity>();
        bool started = false;
        foreach (var s in subs)
        {
            if (s is CivilDb.AlignmentSubEntityLine)
            {
                if (!started && run.Count > 0) throw new ArgumentException(Unsupported("starts with a curve"));
                if (started) runs.Add(run);
                run = new List<CivilDb.AlignmentSubEntity>();
                tangents.Add((s.StartPoint, s.EndPoint));
                started = true;
            }
            else run.Add(s);
        }
        if (run.Count > 0) throw new ArgumentException(Unsupported("ends with a curve"));
        if (tangents.Count == 0) throw new ArgumentException(Unsupported("has no tangents"));

        model.Pis.Add(tangents[0].s);
        model.Curves.Add(null);
        for (int j = 0; j + 1 < tangents.Count; j++)
        {
            model.Pis.Add(Intersect(tangents[j].s, tangents[j].e, tangents[j + 1].s, tangents[j + 1].e));
            var r = runs[j];
            if (r.Count == 0) { model.Curves.Add(null); continue; }
            var arcs = r.OfType<CivilDb.AlignmentSubEntityArc>().ToList();
            if (arcs.Count != 1) throw new ArgumentException(Unsupported($"has {arcs.Count} arcs between tangents {j + 1} and {j + 2} (compound, reverse or spiral-only curve)"));
            var curve = new Curve { Radius = arcs[0].Radius };
            if (r[0] is CivilDb.AlignmentSubEntitySpiral sIn)
            {
                curve.SpiralIn = sIn.Length;
                try { model.SpiralType = sIn.SpiralDefinition; } catch { }
            }
            if (r.Count > 1 && r[^1] is CivilDb.AlignmentSubEntitySpiral sOut) curve.SpiralOut = sOut.Length;
            if (r.Count > 3 || (r.Count == 3 && (r[0] is not CivilDb.AlignmentSubEntitySpiral || r[2] is not CivilDb.AlignmentSubEntitySpiral)))
                throw new ArgumentException(Unsupported($"has a curve group of {r.Count} parts between tangents {j + 1} and {j + 2}"));
            model.Curves.Add(curve);
        }
        model.Pis.Add(tangents[^1].e);
        model.Curves.Add(null);
        return model;
    }

    /// <summary>Deflection angle (radians, 0..pi) at interior PI i.</summary>
    private static double Deflection(PiModel m, int i)
    {
        var a = m.Pis[i] - m.Pis[i - 1];
        var b = m.Pis[i + 1] - m.Pis[i];
        return a.GetAngleTo(b);
    }

    /// <summary>
    /// Tangent lengths (PI to TS / ST) of the curve at PI i on its back and ahead side. Circular: R tan(D/2); with
    /// spirals the usual approximation (R + p) tan(D/2) + k, p = Ls^2 / 24R, k = Ls / 2. Throws when the spirals alone
    /// turn more than the deflection.
    /// </summary>
    private static (double back, double ahead) TangentLengths(PiModel m, int i)
    {
        if (m.Curves[i] is not Curve cv || cv.Radius <= 0) return (0, 0);
        double d = Deflection(m, i);
        if (d < 1e-9) throw new ArgumentException($"alignment_geometry_edit: PI {i + 1} has no deflection (its tangents are in line); remove its curve.");
        double r = cv.Radius;
        double thIn = cv.SpiralIn / (2 * r), thOut = cv.SpiralOut / (2 * r);
        if (thIn + thOut >= d)
            throw new ArgumentException($"alignment_geometry_edit: at PI {i + 1} the spirals ({cv.SpiralIn} / {cv.SpiralOut}) turn {Deg(thIn + thOut)} deg, " +
                                        $"more than the deflection {Deg(d)} deg; use shorter spirals or a larger radius.");
        double t = Math.Tan(d / 2);
        double pIn = cv.SpiralIn * cv.SpiralIn / (24 * r), pOut = cv.SpiralOut * cv.SpiralOut / (24 * r);
        return ((r + Math.Max(pIn, pOut)) * t + cv.SpiralIn / 2, (r + Math.Max(pIn, pOut)) * t + cv.SpiralOut / 2);
    }

    /// <summary>Every curve must fit on its tangents: the tangent lengths of neighbouring curves cannot overlap.</summary>
    private static void CheckFit(PiModel m)
    {
        var t = Enumerable.Range(0, m.Pis.Count).Select(i => i == 0 || i == m.Pis.Count - 1 ? (0.0, 0.0) : TangentLengths(m, i)).ToList();
        for (int i = 0; i + 1 < m.Pis.Count; i++)
        {
            double len = m.Pis[i].GetDistanceTo(m.Pis[i + 1]);
            double used = t[i].Item2 + t[i + 1].Item1;
            if (used > len * 1.005 + 1e-6)   // 0.5 % slack for the spiral approximation; Civil 3D has the last word
                throw new ArgumentException($"alignment_geometry_edit: the curve(s) at PI {(t[i].Item2 > 0 ? i + 1 : i + 2)}" +
                    $"{(t[i].Item2 > 0 && t[i + 1].Item1 > 0 ? $" and PI {i + 2}" : "")} do not fit on the tangent between PI {i + 1} and PI {i + 2}: " +
                    $"they need {R3(used)} of its {R3(len)}. Use a smaller radius or shorter spirals. Nothing was changed.");
        }
    }

    /// <summary>Replace the alignment's geometry with tangents through the PIs and the curves of the model.</summary>
    internal static void Build(CivilDb.Alignment al, PiModel m)
    {
        for (int i = 1; i < m.Pis.Count; i++)
            if (m.Pis[i].GetDistanceTo(m.Pis[i - 1]) < 1e-6) throw new ArgumentException($"alignment_geometry_edit: PIs {i} and {i + 1} are at the same point.");
        CheckFit(m);
        al.Entities.Clear();
        var tangents = new List<CivilDb.AlignmentLine>();
        for (int i = 0; i + 1 < m.Pis.Count; i++)
            tangents.Add(al.Entities.AddFixedLine(new Point3d(m.Pis[i].X, m.Pis[i].Y, 0), new Point3d(m.Pis[i + 1].X, m.Pis[i + 1].Y, 0)));
        for (int i = 1; i + 1 < m.Pis.Count; i++)
        {
            if (m.Curves[i] is not Curve cv || cv.Radius <= 0) continue;
            try
            {
                if (cv.SpiralIn > 0 || cv.SpiralOut > 0)
                    al.Entities.AddFreeSCS(tangents[i - 1].EntityId, tangents[i].EntityId, cv.SpiralIn, cv.SpiralOut,
                        CivilDb.SpiralParamType.Length, cv.Radius, false, m.SpiralType);
                else
                    al.Entities.AddFreeCurve(tangents[i - 1].EntityId, tangents[i].EntityId, cv.Radius,
                        CivilDb.CurveParamType.Radius, false, CivilDb.CurveType.Compound);
            }
            catch (Exception ex)
            {
                throw new ArgumentException($"alignment_geometry_edit: the curve at PI {i + 1} (radius {cv.Radius}, spirals {cv.SpiralIn} / {cv.SpiralOut}) " +
                                            $"does not fit between its tangents: {ex.Message}. Nothing was changed.");
            }
        }
    }

    private static int Pi(JsonElement e, string name, int count, bool interior, string what)
    {
        if (!Has(e, name)) throw new ArgumentException($"alignment_geometry_edit: {what} needs '{name}' (PI number, 1 = start).");
        int n = WholeParam(e, name, 0, 1, count);
        if (interior && (n == 1 || n == count)) throw new ArgumentException($"alignment_geometry_edit: {what}: PI {n} is an end of the alignment; curves sit at interior PIs 2 to {count - 1}.");
        return n - 1;
    }

    private static Curve? CurveFrom(JsonElement e, Curve? old)
    {
        bool any = Has(e, "radius") || Has(e, "spiral_in") || Has(e, "spiral_out");
        if (!any) return old;
        double r = DblParam(e, "radius") ?? old?.Radius ?? 0;
        if (r < 0) throw new ArgumentException("alignment_geometry_edit: radius must be positive (0 or null removes the curve).");
        if (r == 0) return null;
        double sIn = DblParam(e, "spiral_in") ?? old?.SpiralIn ?? 0;
        double sOut = DblParam(e, "spiral_out") ?? (Has(e, "spiral_in") ? sIn : old?.SpiralOut ?? 0);
        if (sIn < 0 || sOut < 0) throw new ArgumentException("alignment_geometry_edit: spiral lengths cannot be negative.");
        return new Curve { Radius = r, SpiralIn = sIn, SpiralOut = sOut };
    }

    private static object AlignmentGeometryEdit(EditContext c, JsonElement p)
    {
        var al = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"), OpenMode.ForWrite);
        if (al.AlignmentType is CivilDb.AlignmentType.Offset or CivilDb.AlignmentType.CurbReturn)
            throw new ArgumentException($"alignment_geometry_edit: '{al.Name}' is an {al.AlignmentType} alignment; its geometry follows its parent. Edit the parent.");

        double oldLength = al.Length, oldStart = al.StartingStation, oldEnd = al.EndingStation;
        var refPoint = al.ReferencePoint;
        double refStation = al.ReferencePointStation;

        bool replace = Has(p, "points");
        PiModel before;
        PiModel m;
        if (replace)
        {
            try { before = Read(al); } catch (ArgumentException) { before = new PiModel(); }
            var pts = PtList(p, "points", "alignment_geometry_edit points", 2, 5000);
            m = new PiModel { SpiralType = before.SpiralType };
            m.Pis = pts.Select(q => new Point2d(q.X, q.Y)).ToList();
            m.Curves = m.Pis.Select(_ => (Curve?)null).ToList();
            var perPi = ArrParam(p, "curves", 5000);
            if (perPi.Count > 0 && perPi.Count != m.Pis.Count - 2)
                throw new ArgumentException($"alignment_geometry_edit: 'curves' needs one entry per interior PI ({m.Pis.Count - 2}), got {perPi.Count}.");
            double? radius = PositiveParam(p, "radius");
            for (int i = 1; i + 1 < m.Pis.Count; i++)
            {
                if (perPi.Count > 0)
                {
                    var e = perPi[i - 1];
                    m.Curves[i] = e.ValueKind == JsonValueKind.Null ? null
                        : e.ValueKind == JsonValueKind.Number ? (e.GetDouble() > 0 ? new Curve { Radius = e.GetDouble() } : null)
                        : CurveFrom(e, null);
                }
                else if (radius != null)
                    m.Curves[i] = new Curve { Radius = radius.Value, SpiralIn = DblParam(p, "spiral_in") ?? 0, SpiralOut = DblParam(p, "spiral_out") ?? DblParam(p, "spiral_in") ?? 0 };
            }
        }
        else
        {
            before = Read(al);
            m = Read(al);
            var edits = NeedArr(p, "edits", 500);
            for (int k = 0; k < edits.Count; k++)
            {
                var e = edits[k];
                string what = $"edit {k + 1}";
                switch (Choice(e, "action", "", "move_pi", "set_curve", "remove_curve", "insert_pi", "delete_pi"))
                {
                    case "move_pi":
                    {
                        int i = Pi(e, "pi", m.Pis.Count, false, what);
                        var to = NeedPt(e, "to", $"alignment_geometry_edit {what}");
                        m.Pis[i] = new Point2d(to.X, to.Y);
                        if (Has(e, "radius") || Has(e, "spiral_in") || Has(e, "spiral_out"))
                        {
                            if (i == 0 || i == m.Pis.Count - 1) throw new ArgumentException($"alignment_geometry_edit: {what}: an end PI has no curve.");
                            m.Curves[i] = CurveFrom(e, m.Curves[i]);
                        }
                        break;
                    }
                    case "set_curve":
                    {
                        int i = Pi(e, "pi", m.Pis.Count, true, what);
                        if (!Has(e, "radius") && !Has(e, "spiral_in") && !Has(e, "spiral_out"))
                            throw new ArgumentException($"alignment_geometry_edit: {what}: set_curve needs radius and/or spiral_in / spiral_out.");
                        if (m.Curves[i] == null && !Has(e, "radius"))
                            throw new ArgumentException($"alignment_geometry_edit: {what}: PI {i + 1} has no curve; give a radius.");
                        m.Curves[i] = CurveFrom(e, m.Curves[i]);
                        break;
                    }
                    case "remove_curve":
                        m.Curves[Pi(e, "pi", m.Pis.Count, true, what)] = null;
                        break;
                    case "insert_pi":
                    {
                        if (!Has(e, "after")) throw new ArgumentException($"alignment_geometry_edit: {what}: insert_pi needs 'after' (PI number the new PI follows).");
                        int after = WholeParam(e, "after", 0, 1, m.Pis.Count - 1);
                        var at = NeedPt(e, "at", $"alignment_geometry_edit {what}");
                        m.Pis.Insert(after, new Point2d(at.X, at.Y));
                        m.Curves.Insert(after, CurveFrom(e, null));
                        break;
                    }
                    case "delete_pi":
                    {
                        if (m.Pis.Count <= 2) throw new ArgumentException("alignment_geometry_edit: an alignment needs at least 2 PIs.");
                        int i = Pi(e, "pi", m.Pis.Count, false, what);
                        m.Pis.RemoveAt(i);
                        m.Curves.RemoveAt(i);
                        break;
                    }
                }
            }
            m.Curves[0] = null;
            m.Curves[^1] = null;
        }

        Build(al, m);

        // Keep the stationing: the reference point was the start of the alignment -> the new start gets the old start station.
        var newStart = m.Pis[0];
        bool refAtStart = refPoint.GetDistanceTo(before.Pis.Count > 0 ? before.Pis[0] : refPoint) < 1e-6;
        try
        {
            if (refAtStart || replace)
            {
                al.ReferencePoint = newStart;
                al.ReferencePointStation = refAtStart ? refStation : oldStart;
            }
            else c.Warn($"alignment_geometry_edit: the station reference point of '{al.Name}' was not its start; check its stationing.");
        }
        catch (Exception ex) { c.Warn($"alignment_geometry_edit: the starting station could not be restored ({ex.Message})."); }

        var profiles = al.GetProfileIds().Cast<ObjectId>().Select(id => Safe(() => ((CivilDb.Profile)c.Tr.GetObject(id, OpenMode.ForRead)).Name)).ToList();
        int views = Safe(() => al.GetProfileViewIds().Count) is int v ? v : 0;
        int sampleGroups = Safe(() => al.GetSampleLineGroupIds().Count) is int sg ? sg : 0;
        if (Math.Abs(al.EndingStation - oldEnd) > 1e-3 && profiles.Count > 0)
            c.Warn($"alignment_geometry_edit: the alignment now ends at {R3(al.EndingStation)} (was {R3(oldEnd)}); check profiles drawn by PVI, " +
                   "profile view station ranges and sample lines past the new end.");
        return new
        {
            alignment = al.Name, handle = H(al.ObjectId), mode = replace ? "replace" : "edits",
            before = new { length = R3(oldLength), startStation = R3(oldStart), endStation = R3(oldEnd), pis = before.Pis.Count > 0 ? before.Out() : null },
            after = new { length = R3(al.Length), startStation = R3(al.StartingStation), endStation = R3(al.EndingStation), pis = m.Out() },
            dependents = new { profiles, profileViews = views, sampleLineGroups = sampleGroups },
            note = "Surface profiles, profile views and corridors follow the new geometry when they rebuild; profiles drawn by PVI keep their stations.",
        };
    }
}
