namespace C3dMcpBridge;

/// <summary>Drawing new plain AutoCAD entities: lines, polylines, points, circles, arcs, text, hatches, dimensions, leaders, tables.</summary>
internal static class DrawOps
{
    private const double DefaultTextHeight = 2.5;

    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["draw_line"] = DrawLine;
        ops["draw_polyline"] = DrawPolyline;
        ops["draw_point"] = DrawPoint;
        ops["draw_circle"] = DrawCircle;
        ops["draw_arc"] = DrawArc;
        ops["draw_text"] = DrawText;
        ops["draw_mtext"] = DrawMText;
        ops["draw_annotations"] = DrawAnnotations;
        ops["draw_hatch"] = DrawHatch;
        ops["draw_dimension"] = DrawDimension;
        ops["draw_leader"] = DrawLeader;
        ops["draw_table"] = DrawTable;
    }

    private static object DrawAnnotations(EditContext c, JsonElement p)
    {
        var items = NeedArr(p, "items", 5000);
        foreach (var item in items)
        {
            _ = NeedStr(item, "op") switch
            {
                "draw_line" => DrawLine(c, item),
                "draw_text" => DrawText(c, item),
                "draw_mtext" => DrawMText(c, item),
                _ => throw new ArgumentException("draw_annotations accepts draw_line, draw_text, and draw_mtext items."),
            };
        }
        return new { drawn = items.Count };
    }

    // ---------------------------------------------------------------- geometry

    private static object DrawLine(EditContext c, JsonElement p)
    {
        var a = NeedPt(p, "start", "draw_line");
        var b = NeedPt(p, "end", "draw_line");
        if (a.DistanceTo(b) < 1e-9) throw new ArgumentException("draw_line: start and end are the same point.");
        return new { handle = H(c.Append(new Line(a, b), p)) };
    }

    private static object DrawPolyline(EditContext c, JsonElement p)
    {
        var pts = PtList(p, "points", "draw_polyline", 2, 20000);
        bool closed = BoolParam(p, "closed") ?? false;
        // One elevation throughout: a light 2D polyline. Varying elevations: a 3D polyline.
        bool flat = pts.All(q => Math.Abs(q.Z - pts[0].Z) < 1e-9);
        Entity e = flat ? FlatPolyline(pts, closed) : new Polyline3d(Poly3dType.SimplePoly, new Point3dCollection(pts.ToArray()), closed);
        var id = c.Append(e, p);
        return new { handle = H(id), type = DxfOrName(id), vertices = pts.Count };
    }

    private static object DrawPoint(EditContext c, JsonElement p) =>
        new { handle = H(c.Append(new DBPoint(NeedPt(p, "at", "draw_point")), p)) };

    private static object DrawCircle(EditContext c, JsonElement p)
    {
        var e = new Circle(NeedPt(p, "center", "draw_circle"), Vector3d.ZAxis, NeedPositive(p, "radius"));
        return new { handle = H(c.Append(e, p)) };
    }

    private static object DrawArc(EditContext c, JsonElement p)
    {
        var e = new Arc(NeedPt(p, "center", "draw_arc"), NeedPositive(p, "radius"),
            Rad(NeedDbl(p, "start_deg")), Rad(NeedDbl(p, "end_deg")));   // counter-clockwise from start to end
        return new { handle = H(c.Append(e, p)), length = R3(e.Length) };
    }

    private static object DrawHatch(EditContext c, JsonElement p)
    {
        var pts = PtList(p, "points", "draw_hatch", 3, 5000);
        string pattern = StrParam(p, "pattern") ?? "SOLID";
        bool keepBoundary = BoolParam(p, "keep_boundary") ?? true;

        // Boundary first: a hatch built on a real closed polyline is associative and reports its area reliably.
        var boundary = FlatPolyline(pts, closed: true);
        var boundaryId = c.Append(boundary, p);
        double area = boundary.Area;

        var h = new Hatch();
        var id = c.Append(h, p);
        h.Normal = Vector3d.ZAxis;
        h.Elevation = pts[0].Z;
        try { h.SetHatchPattern(HatchPatternType.PreDefined, pattern); }
        catch { throw new ArgumentException($"draw_hatch: unknown hatch pattern '{pattern}' (e.g. SOLID, ANSI31, ANSI37, AR-CONC)."); }
        if (PositiveParam(p, "scale") is double scale && !SameName(pattern, "SOLID")) h.PatternScale = scale;
        h.Associative = keepBoundary;
        h.AppendLoop(HatchLoopTypes.External, new ObjectIdCollection { boundaryId });
        h.EvaluateHatch(true);
        if (!keepBoundary) boundary.Erase();
        return new { handle = H(id), pattern, area = R3(area), boundaryHandle = keepBoundary ? H(boundaryId) : null };
    }

    // ---------------------------------------------------------------- annotation

    private static object DrawText(EditContext c, JsonElement p)
    {
        var t = new DBText
        {
            TextString = NeedStr(p, "text"),
            Position = NeedPt(p, "at", "draw_text"),
            Height = PositiveParam(p, "height") ?? DefaultTextHeight,
            Rotation = Rad(DblParam(p, "rotation_deg") ?? 0),
        };
        var id = c.Append(t, p);
        if (StrParam(p, "style") is string style) t.TextStyleId = c.Symbol(c.Db.TextStyleTableId, style, "Text style");
        return new { handle = H(id) };
    }

    private static object DrawMText(EditContext c, JsonElement p)
    {
        var t = new MText
        {
            Contents = NeedStr(p, "text"),
            Location = NeedPt(p, "at", "draw_mtext"),
            TextHeight = PositiveParam(p, "height") ?? DefaultTextHeight,
            Rotation = Rad(DblParam(p, "rotation_deg") ?? 0),
        };
        if (PositiveParam(p, "width") is double width) t.Width = width;
        var id = c.Append(t, p);
        if (StrParam(p, "style") is string style) t.TextStyleId = c.Symbol(c.Db.TextStyleTableId, style, "Text style");
        return new { handle = H(id) };
    }

    /// <summary>
    /// Linear (aligned, horizontal, vertical, rotated), radial, diametric, angular (3-point or between two lines), arc
    /// length and ordinate dimensions. Radial, diametric and arc length can take an existing circle or arc by handle.
    /// </summary>
    private static object DrawDimension(EditContext c, JsonElement p)
    {
        string text = StrParam(p, "text") ?? "";
        string type = Choice(p, "type", "aligned", "aligned", "horizontal", "vertical", "rotated", "radial", "diametric",
                             "angular", "angular_lines", "arc_length", "ordinate");
        var dimStyle = StrParam(p, "style") is string ds ? c.Symbol(c.Db.DimStyleTableId, ds, "Dimension style") : c.Db.Dimstyle;
        string op = "draw_dimension";

        // circle / arc given by handle: centre and radius from it
        (Point3d center, double radius, Arc? arc)? CircleOf()
        {
            if (StrParam(p, "handle") is not string h) return null;
            return c.Tr.GetObject(IdFromHandle(c.Db, h), OpenMode.ForRead) switch
            {
                Circle ci => (ci.Center, ci.Radius, null),
                Arc ar => (ar.Center, ar.Radius, ar),
                var o => throw new ArgumentException($"{op}: {h} ({DxfOrName(o.ObjectId)}) is not a circle or arc."),
            };
        }
        Point3d OnCircle(Point3d center, double r)
        {
            double ang = Rad(DblParam(p, "angle_deg") ?? 45);
            return OptPt(p, "chord_point", op) is Point3d q
                ? center + (q - center).GetNormal() * r
                : new Point3d(center.X + r * Math.Cos(ang), center.Y + r * Math.Sin(ang), center.Z);
        }

        Dimension dim;
        double measured;
        switch (type)
        {
            case "radial":
            {
                var circle = CircleOf();
                var center = circle?.center ?? NeedPt(p, "center", op);
                double r = circle?.radius ?? (OptPt(p, "chord_point", op) is Point3d q ? q.DistanceTo(center) : throw new ArgumentException($"{op}: radial needs 'handle' (circle/arc) or center + chord_point."));
                var chord = OnCircle(center, r);
                dim = new RadialDimension(center, chord, DblParam(p, "leader_length") ?? 0, text, dimStyle);
                measured = r;
                break;
            }
            case "diametric":
            {
                var circle = CircleOf();
                Point3d a, b;
                if (circle is { } ci) { a = OnCircle(ci.center, ci.radius); b = ci.center + (ci.center - a); }
                else { a = NeedPt(p, "chord_point", op); b = NeedPt(p, "far_chord_point", op); }
                dim = new DiametricDimension(a, b, DblParam(p, "leader_length") ?? 0, text, dimStyle);
                measured = a.DistanceTo(b);
                break;
            }
            case "angular":
            {
                var center = NeedPt(p, "center", op);
                var a = NeedPt(p, "from", op); var b = NeedPt(p, "to", op);
                var arcAt = NeedPt(p, "arc_at", op);
                dim = new Point3AngularDimension(center, a, b, arcAt, text, dimStyle);
                measured = Deg((a - center).GetAngleTo(b - center));
                break;
            }
            case "angular_lines":
            {
                var l1 = PtList(p, "line1", $"{op} line1", 2, 2); var l2 = PtList(p, "line2", $"{op} line2", 2, 2);
                dim = new LineAngularDimension2(l1[0], l1[1], l2[0], l2[1], NeedPt(p, "arc_at", op), text, dimStyle);
                measured = Deg((l1[1] - l1[0]).GetAngleTo(l2[1] - l2[0]));
                break;
            }
            case "arc_length":
            {
                var circle = CircleOf();
                Point3d center, a, b;
                if (circle is { arc: Arc ar }) { center = ar.Center; a = ar.StartPoint; b = ar.EndPoint; }
                else { center = NeedPt(p, "center", op); a = NeedPt(p, "from", op); b = NeedPt(p, "to", op); }
                dim = new ArcDimension(center, a, b, NeedPt(p, "arc_at", op), text, dimStyle);
                measured = circle is { arc: Arc arc2 } ? arc2.Length : (a - center).Length * (a - center).GetAngleTo(b - center);
                break;
            }
            case "ordinate":
            {
                var at = NeedPt(p, "at", op);
                var leaderEnd = NeedPt(p, "leader_end", op);
                bool xAxis = Choice(p, "axis", "x", "x", "y") == "x";   // x: the dimension measures X (an easting)
                dim = new OrdinateDimension(xAxis, at, leaderEnd, text, dimStyle);
                measured = xAxis ? at.X : at.Y;
                break;
            }
            default:
            {
                var a = NeedPt(p, "from", op);
                var b = NeedPt(p, "to", op);
                if (a.DistanceTo(b) < 1e-9) throw new ArgumentException($"{op}: 'from' and 'to' are the same point.");
                var lineAt = NeedPt(p, "line_at", op);
                double rot = type == "vertical" ? Math.PI / 2 : type == "rotated" ? Rad(NeedDbl(p, "angle_deg")) : 0;
                if (type == "aligned") { dim = new AlignedDimension(a, b, lineAt, text, dimStyle); measured = a.DistanceTo(b); }
                else
                {
                    dim = new RotatedDimension(rot, a, b, lineAt, text, dimStyle);
                    var dir = new Vector3d(Math.Cos(rot), Math.Sin(rot), 0);
                    measured = Math.Abs((b - a).DotProduct(dir));
                }
                break;
            }
        }
        var id = c.Append(dim, p);
        dim.DimensionStyle = dimStyle;   // SetDatabaseDefaults sets the current style; keep the one asked for
        return new { handle = H(id), type, measurement = R3(measured), unit = type is "angular" or "angular_lines" ? "degrees" : "drawing units" };
    }

    private static object DrawLeader(EditContext c, JsonElement p)
    {
        var arrow = NeedPt(p, "arrow_at", "draw_leader");
        var textAt = NeedPt(p, "text_at", "draw_leader");
        if (arrow.DistanceTo(textAt) < 1e-9) throw new ArgumentException("draw_leader: arrow_at and text_at are the same point.");
        double? height = PositiveParam(p, "height");

        var ml = new MLeader();
        var id = c.Append(ml, p);
        if (StrParam(p, "style") is string mls) ml.MLeaderStyle = c.MLeaderStyleId(mls);
        int line = ml.AddLeaderLine(ml.AddLeader());
        ml.AddFirstVertex(line, arrow);
        ml.AddLastVertex(line, textAt);
        var mt = new MText { Contents = NeedStr(p, "text"), TextHeight = height ?? DefaultTextHeight };
        mt.SetDatabaseDefaults(c.Db);
        ml.ContentType = ContentType.MTextContent;
        ml.MText = mt;
        ml.TextLocation = textAt;
        if (height != null) ml.TextHeight = height.Value;   // otherwise the multileader style decides
        return new { handle = H(id) };
    }

    /// <summary>A table from 'rows', or from a CSV file ('csv', 0.31: the import side of table_export).</summary>
    private static object DrawTable(EditContext c, JsonElement p)
    {
        if (Has(p, "csv"))
        {
            if (Has(p, "rows")) throw new ArgumentException("draw_table: give rows or csv, not both.");
            string path = NeedFullPath(p, "csv", "draw_table");
            var rows = Csv.ReadFile(path, "draw_table", StrParam(p, "delimiter"), 2000);
            return MakeTable(c, p, rows, StrParam(p, "title"));
        }
        var data = NeedArr(p, "rows", 2000).Select((row, i) => row.ValueKind == JsonValueKind.Array
            ? row.EnumerateArray().Select(Text).ToList()
            : throw new ArgumentException($"draw_table: row {i + 1} must be a list of cell values.")).ToList();
        return MakeTable(c, p, data, StrParam(p, "title"));
    }

    /// <summary>An AutoCAD table at p.at (text_height, row_height, column_width, layer, layout from p).</summary>
    internal static object MakeTable(EditContext c, JsonElement p, List<List<string>> data, string? title)
    {
        int cols = data.Count == 0 ? 0 : data.Max(r => r.Count);
        if (cols == 0 || cols > 100) throw new ArgumentException("table: 1 to 100 columns are supported.");
        double textHeight = PositiveParam(p, "text_height") ?? DefaultTextHeight;
        int titleRows = title != null ? 1 : 0;

        var t = new Table { TableStyle = c.Db.Tablestyle, Position = NeedPt(p, "at", "table") };
        t.SetSize(data.Count + titleRows, cols);
        t.SetRowHeight(PositiveParam(p, "row_height") ?? textHeight * 2);
        t.SetColumnWidth(PositiveParam(p, "column_width") ?? textHeight * 12);
        if (title != null)
        {
            t.MergeCells(CellRange.Create(t, 0, 0, 0, cols - 1));
            t.Cells[0, 0].TextString = title;
            t.Cells[0, 0].TextHeight = textHeight * 1.2;
        }
        else
        {
            // Without a title, stop the table style from treating row 0 as a merged title row.
            try { t.Rows[0].Style = "Data"; } catch { /* style without that row type */ }
        }
        for (int r = 0; r < data.Count; r++)
            for (int col = 0; col < cols; col++)
            {
                var cell = t.Cells[r + titleRows, col];
                cell.TextString = col < data[r].Count ? data[r][col] : "";
                cell.TextHeight = textHeight;
            }
        t.GenerateLayout();
        return new { handle = H(c.Append(t, p)), rows = data.Count + titleRows, columns = cols };
    }
}
