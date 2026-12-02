namespace C3dMcpBridge;

/// <summary>
/// Editing plain AutoCAD geometry (v0.27): offset, explode, join, mirror, break, extend, polyline vertex editing and
/// rectangular / polar arrays. Civil 3D objects are refused (they have their own edit operations). New objects take the
/// layer and properties of their source; replies give their handles.
/// </summary>
internal static class CurveEditOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["entity_offset"] = EntityOffset;
        ops["entity_explode"] = EntityExplode;
        ops["entity_join"] = EntityJoin;
        ops["entity_mirror"] = EntityMirror;
        ops["curve_break"] = CurveBreak;
        ops["curve_extend"] = CurveExtend;
        ops["polyline_edit"] = PolylineEdit;
        ops["entity_array"] = EntityArray;
    }

    private const double Tol = 1e-8;

    /// <summary>Add a new entity next to its source: same owner block (model space or a layout), same properties.</summary>
    private static ObjectId AddLike(EditContext c, Entity source, Entity e, string? layer = null)
    {
        var owner = (BlockTableRecord)c.Tr.GetObject(source.OwnerId, OpenMode.ForWrite);
        var id = owner.AppendEntity(e);
        c.Tr.AddNewlyCreatedDBObject(e, true);
        if (layer != null) e.LayerId = LayerId(c.Db, c.Tr, layer);
        return id;
    }

    private static Curve OpenCurve(EditContext c, JsonElement p, string op, string name = "handle")
    {
        string h = NeedStr(p, name);
        var obj = c.Tr.GetObject(IdFromHandle(c.Db, h), OpenMode.ForWrite);
        if (obj is CivilDb.Entity) throw new ArgumentException($"{op}: {h} is a Civil 3D object; {op} works on plain AutoCAD curves.");
        return obj as Curve ?? throw new ArgumentException($"{op}: {h} ({DxfOrName(obj.ObjectId)}) is not a curve (line, arc, circle, polyline, spline, ellipse).");
    }

    // ---------------------------------------------------------------- offset

    private static object EntityOffset(EditContext c, JsonElement p)
    {
        double dist = NeedPositive(p, "distance");
        int count = WholeParam(p, "count", 1, 1, 100);
        Point3d? side = OptPt(p, "side", "entity_offset side");
        string sign = Choice(p, "direction", side == null ? "positive" : "auto", "auto", "positive", "negative", "both");
        if (sign == "auto" && side == null) throw new ArgumentException("entity_offset: give 'side' (a point on the side to offset to) or direction positive / negative / both.");
        var ents = c.OpenEntities(p, plainOnlyFor: "entity_offset");
        var rows = new List<object>();
        int total = 0;
        foreach (var e in ents)
        {
            if (e is not Curve cv) throw new ArgumentException($"entity_offset: {H(e.ObjectId)} ({DxfOrName(e.ObjectId)}) is not a curve.");
            var signs = sign switch
            {
                "positive" => new[] { 1.0 }, "negative" => new[] { -1.0 }, "both" => new[] { 1.0, -1.0 },
                _ => new[] { PickSide(cv, dist, side!.Value) },
            };
            var made = new List<string>();
            foreach (double s in signs)
                for (int k = 1; k <= count; k++)
                {
                    DBObjectCollection pieces;
                    try { pieces = cv.GetOffsetCurves(s * dist * k); }
                    catch (Exception ex) { throw new ArgumentException($"entity_offset: {H(e.ObjectId)} cannot be offset by {s * dist * k}: {ex.Message}"); }
                    foreach (DBObject o in pieces)
                        if (o is Entity ne) made.Add(H(AddLike(c, e, ne, StrParam(p, "layer"))));
                }
            total += made.Count;
            rows.Add(new { source = H(e.ObjectId), handles = made });
        }
        return new { created = total, objects = rows };
    }

    /// <summary>+1 or -1: the offset sign whose result lies nearer to the side point.</summary>
    private static double PickSide(Curve cv, double dist, Point3d side)
    {
        double Near(double s)
        {
            try
            {
                var pieces = cv.GetOffsetCurves(s * dist);
                double best = double.MaxValue;
                foreach (DBObject o in pieces)
                {
                    if (o is Curve oc) best = Math.Min(best, oc.GetClosestPointTo(side, false).DistanceTo(side));
                    o.Dispose();
                }
                return best;
            }
            catch { return double.MaxValue; }
        }
        return Near(1) <= Near(-1) ? 1 : -1;
    }

    // ---------------------------------------------------------------- explode

    private static object EntityExplode(EditContext c, JsonElement p)
    {
        var ents = c.OpenEntities(p, plainOnlyFor: "entity_explode");
        bool keep = BoolParam(p, "keep_original") ?? false;
        var rows = new List<object>();
        foreach (var e in ents)
        {
            var parts = new DBObjectCollection();
            try { e.Explode(parts); }
            catch (Exception ex) { throw new ArgumentException($"entity_explode: {H(e.ObjectId)} ({DxfOrName(e.ObjectId)}) cannot be exploded: {ex.Message}"); }
            if (parts.Count == 0) throw new ArgumentException($"entity_explode: {H(e.ObjectId)} ({DxfOrName(e.ObjectId)}) does not explode into anything.");
            var made = new List<string>();
            var types = new Dictionary<string, int>();
            foreach (DBObject o in parts)
            {
                if (o is not Entity ne) { o.Dispose(); continue; }
                made.Add(H(AddLike(c, e, ne)));
                string t = DxfOrName(ne.ObjectId);
                types[t] = types.TryGetValue(t, out var n) ? n + 1 : 1;
            }
            if (!keep) e.Erase();
            rows.Add(new { source = H(e.ObjectId), erased = !keep, handles = made, types });
        }
        return new { exploded = rows.Count, objects = rows,
                     note = "A block with attributes explodes into its attribute definitions (tags), as AutoCAD's EXPLODE does." };
    }

    // ---------------------------------------------------------------- join

    /// <summary>A line or arc as a 2-vertex polyline (bulge for the arc), so lines and arcs can be joined into one polyline.</summary>
    private static Polyline? AsPolyline(Curve cv)
    {
        switch (cv)
        {
            case Line ln:
            {
                var pl = new Polyline();
                pl.AddVertexAt(0, new Point2d(ln.StartPoint.X, ln.StartPoint.Y), 0, 0, 0);
                pl.AddVertexAt(1, new Point2d(ln.EndPoint.X, ln.EndPoint.Y), 0, 0, 0);
                pl.Elevation = ln.StartPoint.Z;
                return pl;
            }
            case Arc a:
            {
                double sweep = a.EndAngle - a.StartAngle;
                if (sweep < 0) sweep += 2 * Math.PI;
                var pl = new Polyline();
                pl.AddVertexAt(0, new Point2d(a.StartPoint.X, a.StartPoint.Y), Math.Tan(sweep / 4), 0, 0);
                pl.AddVertexAt(1, new Point2d(a.EndPoint.X, a.EndPoint.Y), 0, 0, 0);
                pl.Elevation = a.Center.Z;
                return pl;
            }
            default: return null;
        }
    }

    private static object EntityJoin(EditContext c, JsonElement p)
    {
        var target = OpenCurve(c, p, "entity_join");
        var others = c.OpenEntities(p, plainOnlyFor: "entity_join").Where(e => e.ObjectId != target.ObjectId).ToList();
        if (others.Count == 0) throw new ArgumentException("entity_join: give the curves to join in 'handles' (other than 'handle').");
        Entity host = target;
        bool converted = false;
        // Lines and arcs only join with their own kind; turn the target into a polyline when mixed curves are joined.
        if (target is Line or Arc && others.Any(o => o.GetType() != target.GetType()))
        {
            var pl = AsPolyline(target)!;
            pl.SetPropertiesFrom(target);
            AddLike(c, target, pl);
            target.Erase();
            host = pl;
            converted = true;
        }
        IntegerCollection joined;
        try { joined = host.JoinEntities(others.ToArray()); }
        catch (Exception ex) { throw new ArgumentException($"entity_join: the curves cannot be joined ({ex.Message}). They must meet end to end (and lie in one plane for a polyline)."); }
        var joinedIds = new List<string>();
        foreach (int i in joined) { joinedIds.Add(H(others[i].ObjectId)); others[i].Erase(); }
        var left = others.Where((o, i) => !joined.Contains(i)).Select(o => H(o.ObjectId)).ToList();
        if (joinedIds.Count == 0) throw new ArgumentException("entity_join: none of the curves could be joined; they must touch the target's ends.");
        return new
        {
            handle = H(host.ObjectId), type = DxfOrName(host.ObjectId), convertedToPolyline = converted, joined = joinedIds, notJoined = left,
            length = Safe(() => R3(((Curve)host).GetDistanceAtParameter(((Curve)host).EndParam))),
        };
    }

    // ---------------------------------------------------------------- mirror

    private static object EntityMirror(EditContext c, JsonElement p)
    {
        var a = NeedPt(p, "from", "entity_mirror");
        var b = NeedPt(p, "to", "entity_mirror");
        if (a.DistanceTo(b) < Tol) throw new ArgumentException("entity_mirror: 'from' and 'to' define the mirror line and must differ.");
        bool keep = BoolParam(p, "keep_original") ?? true;
        bool mirrorText = BoolParam(p, "mirror_text") ?? false;
        var m = Matrix3d.Mirroring(new Line3d(a, b));
        var ents = c.OpenEntities(p, plainOnlyFor: "entity_mirror");
        var handles = new List<string>();
        foreach (var group in ents.GroupBy(e => e.OwnerId))
        {
            var targets = new List<Entity>();
            if (keep)
            {
                var map = new IdMapping();
                c.Db.DeepCloneObjects(new ObjectIdCollection(group.Select(e => e.ObjectId).ToArray()), group.Key, map, false);
                foreach (var e in group) targets.Add((Entity)c.Tr.GetObject(map[e.ObjectId].Value, OpenMode.ForWrite));
            }
            else targets.AddRange(group);
            foreach (var t in targets)
            {
                if (!mirrorText && t is DBText or MText) KeepReadable(t, m);
                else t.TransformBy(m);
                handles.Add(H(t.ObjectId));
            }
        }
        return new { mirrored = handles.Count, keptOriginal = keep, handles,
                     note = mirrorText ? null : "Text was moved to its mirrored position and stays readable (AutoCAD's MIRRTEXT = 0)." };
    }

    /// <summary>Move text to its mirrored place without reversing it (MIRRTEXT 0): only its insertion point is mirrored.</summary>
    private static void KeepReadable(Entity t, Matrix3d m)
    {
        switch (t)
        {
            case DBText dt:
            {
                Point3d anchor = dt.Justify == AttachmentPoint.BaseLeft ? dt.Position : dt.AlignmentPoint;
                var moved = anchor.TransformBy(m);
                dt.TransformBy(Matrix3d.Displacement(moved - anchor));
                break;
            }
            case MText mt:
                mt.TransformBy(Matrix3d.Displacement(mt.Location.TransformBy(m) - mt.Location));
                break;
        }
    }

    // ---------------------------------------------------------------- break

    private static object CurveBreak(EditContext c, JsonElement p)
    {
        var cv = OpenCurve(c, p, "curve_break");
        string h = H(cv.ObjectId);
        bool gap = Has(p, "between");
        var raw = gap ? PtList(p, "between", "curve_break between", 2, 2) : PtList(p, "at", "curve_break at", 1, 500);
        var on = raw.Select(q => cv.GetClosestPointTo(q, false)).ToList();
        double tol = DblParam(p, "tolerance") ?? 0.01;
        for (int i = 0; i < raw.Count; i++)
            if (raw[i].DistanceTo(on[i]) > tol)
                throw new ArgumentException($"curve_break: point [{R3(raw[i].X)}, {R3(raw[i].Y)}] is {R3(raw[i].DistanceTo(on[i]))} from the curve (more than tolerance, default 0.01).");
        if (cv.Closed && !gap && on.Count < 2)
            throw new ArgumentException("curve_break: a closed curve needs at least two break points (or 'between').");
        // split at the points in curve order
        var ordered = on.OrderBy(q => cv.GetParameterAtPoint(q)).ToList();
        DBObjectCollection pieces;
        try { pieces = cv.GetSplitCurves(new Point3dCollection(ordered.ToArray())); }
        catch (Exception ex) { throw new ArgumentException($"curve_break: {h} cannot be split there: {ex.Message}"); }
        var made = new List<(Curve c, string h)>();
        foreach (DBObject o in pieces)
            if (o is Curve pc) made.Add((pc, H(AddLike(c, cv, pc))));
        var removed = new List<string>();
        if (gap)
        {
            // drop the piece between the two points: the one whose middle lies between them along the original curve
            double t0 = cv.GetParameterAtPoint(ordered[0]), t1 = cv.GetParameterAtPoint(ordered[1]);
            foreach (var (pc, ph) in made)
            {
                double mid = cv.GetParameterAtPoint(cv.GetClosestPointTo(pc.GetPointAtParameter((pc.StartParam + pc.EndParam) / 2), false));
                if (mid > t0 + Tol && mid < t1 - Tol) { pc.Erase(); removed.Add(ph); }
            }
        }
        cv.Erase();
        return new { source = h, pieces = made.Select(x => x.h).Where(x => !removed.Contains(x)).ToList(), removedGap = removed };
    }

    // ---------------------------------------------------------------- extend

    private static object CurveExtend(EditContext c, JsonElement p)
    {
        var cv = OpenCurve(c, p, "curve_extend");
        if (cv.Closed) throw new ArgumentException("curve_extend: a closed curve has no ends to extend.");
        Point3d? to = OptPt(p, "to", "curve_extend to");
        string? boundaryHandle = StrParam(p, "boundary");
        if ((to == null) == (boundaryHandle == null)) throw new ArgumentException("curve_extend: give either 'to' (a point) or 'boundary' (handle of the curve to extend to).");
        string end = Choice(p, "end", "auto", "auto", "start", "end");

        Point3d target;
        bool atStart;
        if (to != null)
        {
            target = to.Value;
            atStart = end == "start" || (end == "auto" && target.DistanceTo(cv.StartPoint) < target.DistanceTo(cv.EndPoint));
        }
        else
        {
            var b = c.Tr.GetObject(IdFromHandle(c.Db, boundaryHandle!), OpenMode.ForRead) as Entity
                    ?? throw new ArgumentException($"curve_extend: boundary {boundaryHandle} is not a drawing entity.");
            var hits = new Point3dCollection();
            cv.IntersectWith(b, Intersect.ExtendThis, hits, IntPtr.Zero, IntPtr.Zero);
            // only hits beyond the curve's current extent count
            var beyond = hits.Cast<Point3d>().Where(q => cv.GetClosestPointTo(q, false).DistanceTo(q) > 1e-6).ToList();
            if (beyond.Count == 0) throw new ArgumentException($"curve_extend: extended, {H(cv.ObjectId)} does not reach boundary {boundaryHandle}.");
            (Point3d pt, bool start, double d) Best(bool start)
            {
                var from = start ? cv.StartPoint : cv.EndPoint;
                var q = beyond.OrderBy(x => x.DistanceTo(from)).First();
                return (q, start, q.DistanceTo(from));
            }
            var pick = end switch { "start" => Best(true), "end" => Best(false), _ => new[] { Best(true), Best(false) }.OrderBy(x => x.d).First() };
            target = pick.pt; atStart = pick.start;
        }
        double before = cv.GetDistanceAtParameter(cv.EndParam);
        try { cv.Extend(atStart, target); }
        catch (Exception ex) { throw new ArgumentException($"curve_extend: {H(cv.ObjectId)} cannot be extended to [{R3(target.X)}, {R3(target.Y)}] ({ex.Message}); the point must lie on the curve's extension."); }
        return new { handle = H(cv.ObjectId), end = atStart ? "start" : "end", to = P3(target),
                     lengthBefore = R3(before), lengthAfter = R3(cv.GetDistanceAtParameter(cv.EndParam)) };
    }

    // ---------------------------------------------------------------- polyline vertices

    private static object PolylineEdit(EditContext c, JsonElement p)
    {
        string h = NeedStr(p, "handle");
        var pl = c.Tr.GetObject(IdFromHandle(c.Db, h), OpenMode.ForWrite) as Polyline
                 ?? throw new ArgumentException($"polyline_edit: {h} is not a lightweight polyline (LWPOLYLINE).");
        var done = new List<string>();
        foreach (var (e, k) in ArrParam(p, "edits", 1000).Select((e, k) => (e, k + 1)))
        {
            string what = $"polyline_edit edit {k}";
            int Vertex(string name, int max) => Has(e, name) ? WholeParam(e, name, 0, 0, max)
                : throw new ArgumentException($"{what}: give '{name}' (0-based vertex index, 0 to {max}).");
            switch (Choice(e, "action", "", "insert", "remove", "move", "bulge", "width"))
            {
                case "insert":
                {
                    int i = Vertex("index", pl.NumberOfVertices);
                    var at = NeedPt(e, "at", what);
                    pl.AddVertexAt(i, new Point2d(at.X, at.Y), DblParam(e, "bulge") ?? 0, 0, 0);
                    done.Add($"insert {i}");
                    break;
                }
                case "remove":
                {
                    if (pl.NumberOfVertices <= 2) throw new ArgumentException($"{what}: a polyline keeps at least 2 vertices.");
                    int i = Vertex("index", pl.NumberOfVertices - 1);
                    pl.RemoveVertexAt(i);
                    done.Add($"remove {i}");
                    break;
                }
                case "move":
                {
                    int i = Vertex("index", pl.NumberOfVertices - 1);
                    var to = NeedPt(e, "to", what);
                    pl.SetPointAt(i, new Point2d(to.X, to.Y));
                    done.Add($"move {i}");
                    break;
                }
                case "bulge":
                {
                    int i = Vertex("index", pl.NumberOfVertices - 1);
                    double b = Has(e, "bulge") ? NeedDbl(e, "bulge")
                        : DblParam(e, "arc_deg") is double deg ? Math.Tan(Rad(deg) / 4)
                        : throw new ArgumentException($"{what}: give bulge (tan(angle/4), + = counter-clockwise, 0 = straight) or arc_deg.");
                    pl.SetBulgeAt(i, b);
                    done.Add($"bulge {i}");
                    break;
                }
                case "width":
                {
                    double sw = DblParam(e, "start_width") ?? DblParam(e, "width") ?? throw new ArgumentException($"{what}: give width or start_width / end_width.");
                    double ew = DblParam(e, "end_width") ?? sw;
                    if (sw < 0 || ew < 0) throw new ArgumentException($"{what}: widths cannot be negative.");
                    if (Has(e, "index"))
                    {
                        int i = Vertex("index", pl.NumberOfVertices - 1);
                        pl.SetStartWidthAt(i, sw); pl.SetEndWidthAt(i, ew);
                        done.Add($"width {i}");
                    }
                    else { pl.ConstantWidth = sw; done.Add("constant width"); }
                    break;
                }
            }
        }
        if (BoolParam(p, "closed") is bool closed) { pl.Closed = closed; done.Add(closed ? "closed" : "opened"); }
        if (DblParam(p, "elevation") is double z) { pl.Elevation = z; done.Add("elevation"); }
        if (done.Count == 0) throw new ArgumentException("polyline_edit: give edits [{action: insert|remove|move|bulge|width, ...}], closed and/or elevation.");
        var verts = Enumerable.Range(0, pl.NumberOfVertices).Select(i => new
        {
            index = i, at = new[] { R3(pl.GetPoint2dAt(i).X), R3(pl.GetPoint2dAt(i).Y) }, bulge = Math.Round(pl.GetBulgeAt(i), 6),
        }).Take(500).ToList();
        return new { handle = h, done, vertices = pl.NumberOfVertices, closed = pl.Closed, length = R3(pl.Length), points = verts };
    }

    // ---------------------------------------------------------------- array

    private static object EntityArray(EditContext c, JsonElement p)
    {
        var ents = c.OpenEntities(p, plainOnlyFor: "entity_array");
        string kind = Choice(p, "kind", "", "rectangular", "polar", "path");
        var transforms = new List<Matrix3d>();
        switch (kind)
        {
            case "rectangular":
            {
                int rows = WholeParam(p, "rows", 1, 1, 1000), cols = WholeParam(p, "columns", 1, 1, 1000);
                double dy = DblParam(p, "row_spacing") ?? 0, dx = DblParam(p, "column_spacing") ?? 0;
                if (rows > 1 && Math.Abs(dy) < Tol || cols > 1 && Math.Abs(dx) < Tol)
                    throw new ArgumentException("entity_array: give row_spacing for rows > 1 and column_spacing for columns > 1.");
                var rot = Matrix3d.Rotation(Rad(DblParam(p, "angle_deg") ?? 0), Vector3d.ZAxis, Point3d.Origin);
                for (int r = 0; r < rows; r++)
                    for (int k = 0; k < cols; k++)
                        if (r + k > 0) transforms.Add(Matrix3d.Displacement(new Vector3d(k * dx, r * dy, 0).TransformBy(rot)));
                break;
            }
            case "polar":
            {
                var center = NeedPt(p, "center", "entity_array");
                int count = WholeParam(p, "count", 0, 2, 1000);
                if (count < 2) throw new ArgumentException("entity_array: polar needs count (2 or more, the original included).");
                double total = DblParam(p, "angle_deg") ?? 360;
                bool rotate = BoolParam(p, "rotate_items") ?? true;
                double step = Math.Abs(Math.Abs(total) - 360) < 1e-9 ? Rad(total) / count : Rad(total) / (count - 1);
                for (int i = 1; i < count; i++)
                {
                    var rotM = Matrix3d.Rotation(step * i, Vector3d.ZAxis, center);
                    if (rotate) transforms.Add(rotM);
                    else
                    {
                        // move each item along the circle without turning it: displacement of the selection's centre
                        var ext = new Extents3d();
                        foreach (var e in ents) try { ext.AddExtents(e.GeometricExtents); } catch { }
                        var mid = ext.MinPoint + (ext.MaxPoint - ext.MinPoint) / 2;
                        transforms.Add(Matrix3d.Displacement(mid.TransformBy(rotM) - mid));
                    }
                }
                break;
            }
            default:
            {
                // along a path curve at a spacing (or a count), items turned to the path direction when asked
                var path = OpenCurve(c, p, "entity_array", "path");
                double len = path.GetDistanceAtParameter(path.EndParam);
                double? spacing = PositiveParam(p, "spacing");
                int count = Has(p, "count") ? WholeParam(p, "count", 0, 2, 1000) : spacing is double s ? (int)Math.Floor(len / s + 1e-9) + 1 : 0;
                if (count < 2) throw new ArgumentException("entity_array: path needs spacing or count (2 or more).");
                if (count > 1000) throw new ArgumentException("entity_array: more than 1000 items.");
                double step = spacing ?? len / (count - 1);
                bool align = BoolParam(p, "align_items") ?? false;
                var start = path.StartPoint;
                var dir0 = path.GetFirstDerivative(path.StartParam);
                for (int i = 1; i < count; i++)
                {
                    double d = step * i;
                    if (d > len + 1e-9) break;
                    var pt = path.GetPointAtDist(Math.Min(d, len));
                    var m = Matrix3d.Displacement(pt - start);
                    if (align)
                    {
                        var dir = path.GetFirstDerivative(path.GetParameterAtDistance(Math.Min(d, len)));
                        double ang = Math.Atan2(dir.Y, dir.X) - Math.Atan2(dir0.Y, dir0.X);
                        m = Matrix3d.Rotation(ang, Vector3d.ZAxis, pt) * m;
                    }
                    transforms.Add(m);
                }
                break;
            }
        }
        if (transforms.Count * ents.Count > 10000) throw new ArgumentException($"entity_array: {transforms.Count * ents.Count} new objects; the limit is 10000 per operation.");
        var handles = new List<string>();
        foreach (var group in ents.GroupBy(e => e.OwnerId))
        {
            var ids = new ObjectIdCollection(group.Select(e => e.ObjectId).ToArray());
            foreach (var m in transforms)
            {
                var map = new IdMapping();
                c.Db.DeepCloneObjects(ids, group.Key, map, false);
                foreach (var e in group)
                {
                    var copy = (Entity)c.Tr.GetObject(map[e.ObjectId].Value, OpenMode.ForWrite);
                    copy.TransformBy(m);
                    handles.Add(H(copy.ObjectId));
                }
            }
        }
        return new { kind, copies = transforms.Count, created = handles.Count, handles = handles.Take(2000).ToList() };
    }
}
