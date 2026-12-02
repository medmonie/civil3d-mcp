namespace C3dMcpBridge;

/// <summary>
/// How existing objects display (v0.27): draw order, layer overrides per layout viewport (colour, linetype,
/// lineweight, transparency, plot style), hatch pattern / scale / angle / background, and the cells, rows and columns
/// of an existing AutoCAD table.
/// </summary>
internal static class DisplayOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["draw_order"] = DrawOrder;
        ops["layer_viewport_set"] = LayerViewportSet;
        ops["hatch_set"] = HatchSet;
        ops["table_set"] = TableSet;
    }

    // ---------------------------------------------------------------- draw order

    private static object DrawOrder(EditContext c, JsonElement p)
    {
        string to = Choice(p, "to", "", "front", "back", "above", "below");
        var ents = c.OpenEntities(p);
        ObjectId reference = ObjectId.Null;
        if (to is "above" or "below")
        {
            reference = IdFromHandle(c.Db, NeedStr(p, "reference"));
            if (ents.Any(e => e.ObjectId == reference)) throw new ArgumentException("draw_order: 'reference' cannot be one of the objects being moved.");
        }
        var rows = new List<object>();
        foreach (var group in ents.GroupBy(e => e.OwnerId))
        {
            var owner = (BlockTableRecord)c.Tr.GetObject(group.Key, OpenMode.ForRead);
            var dot = (DrawOrderTable)c.Tr.GetObject(owner.DrawOrderTableId, OpenMode.ForWrite);
            var ids = new ObjectIdCollection(group.Select(e => e.ObjectId).ToArray());
            switch (to)
            {
                case "front": dot.MoveToTop(ids); break;
                case "back": dot.MoveToBottom(ids); break;
                default:
                {
                    var refEnt = (Entity)c.Tr.GetObject(reference, OpenMode.ForRead);
                    if (refEnt.OwnerId != group.Key) throw new ArgumentException("draw_order: 'reference' must be in the same space (model space or the same layout) as the objects.");
                    if (to == "above") dot.MoveAbove(ids, reference); else dot.MoveBelow(ids, reference);
                    break;
                }
            }
            rows.Add(new { space = owner.IsLayout ? Safe(() => ((Layout)c.Tr.GetObject(owner.LayoutId, OpenMode.ForRead)).LayoutName) : owner.Name, moved = ids.Count });
        }
        return new { to, moved = ents.Count, spaces = rows };
    }

    // ---------------------------------------------------------------- layer overrides per viewport

    private static object LayerViewportSet(EditContext c, JsonElement p)
    {
        string vh = NeedStr(p, "viewport");
        var vp = c.Tr.GetObject(IdFromHandle(c.Db, vh), OpenMode.ForRead) as Viewport
                 ?? throw new ArgumentException($"layer_viewport_set: {vh} is not a layout viewport (list_viewports gives the handles).");
        bool reset = BoolParam(p, "reset") ?? false;
        Autodesk.AutoCAD.Colors.Color? color = p.TryGetProperty("color", out var cv) && cv.ValueKind != JsonValueKind.Null ? PropValues.Color(cv, "color") : null;
        ObjectId? linetype = StrParam(p, "linetype") is string lt ? ObjectOps.LinetypeId(c, lt) : null;
        LineWeight? lineweight = p.TryGetProperty("lineweight", out var lw) && lw.ValueKind != JsonValueKind.Null ? PropValues.LineWeight(lw, "lineweight") : null;
        Autodesk.AutoCAD.Colors.Transparency? transparency = p.TryGetProperty("transparency", out var tv) && tv.ValueKind != JsonValueKind.Null ? PropValues.Transparency(tv, "transparency") : null;
        string? plotStyle = StrParam(p, "plot_style");
        if (!reset && color == null && linetype == null && lineweight == null && transparency == null && plotStyle == null)
            throw new ArgumentException("layer_viewport_set: give color, linetype, lineweight, transparency, plot_style, or reset: true.");
        var rows = new List<object>();
        foreach (var name in StrList(p, "layers", 500))
        {
            var layer = (LayerTableRecord)c.Tr.GetObject(LayerId(c.Db, c.Tr, name), OpenMode.ForWrite);
            var o = layer.GetViewportOverrides(vp.ObjectId);
            if (reset) o.RemoveOverrides();
            // Switch each override on first: turning the flag on copies the layer's own value into the override
            // (live test 0.27: colour 1 came back as 7 when the flag was set after the value).
            if (color != null) { o.IsColorOverridden = true; o.Color = color; }
            if (linetype != null) { o.IsLinetypeOverridden = true; o.LinetypeObjectId = linetype.Value; }
            if (lineweight != null) { o.IsLineWeightOverridden = true; o.LineWeight = lineweight.Value; }
            if (transparency != null) { o.IsTransparencyOverridden = true; o.Transparency = transparency.Value; }
            if (plotStyle != null)
            {
                if (c.Db.PlotStyleMode) throw new ArgumentException("layer_viewport_set: plot_style needs a named-plot-style (STB) drawing.");
                o.IsPlotStyleOverridden = true; o.PlotStyleName = plotStyle;
            }
            rows.Add(new
            {
                layer = layer.Name, overridden = layer.HasViewportOverrides(vp.ObjectId),
                color = o.IsColorOverridden ? PropValues.ColorOut(o.Color) : null,
                lineweight = o.IsLineWeightOverridden ? PropValues.LineWeightOut(o.LineWeight) : null,
                transparency = o.IsTransparencyOverridden ? PropValues.TransparencyOut(o.Transparency) : null,
            });
        }
        return new { viewport = vh, layers = rows, note = "Overrides apply in this viewport only; the layer keeps its own properties elsewhere (VP columns of the Layer Manager)." };
    }

    // ---------------------------------------------------------------- hatches

    private static object HatchSet(EditContext c, JsonElement p)
    {
        var ents = c.OpenEntities(p);
        string? pattern = StrParam(p, "pattern");
        double? scale = PositiveParam(p, "scale");
        double? angle = DblParam(p, "angle_deg") is double a ? Rad(a) : null;
        Autodesk.AutoCAD.Colors.Color? background = null;
        if (p.TryGetProperty("background_color", out var bg) && bg.ValueKind != JsonValueKind.Null)
            background = bg.ValueKind == JsonValueKind.String && SameName(bg.GetString(), "none")
                ? Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.None, 257)
                : PropValues.Color(bg, "background_color");
        bool? associative = BoolParam(p, "associative");
        if (pattern == null && scale == null && angle == null && background == null && associative == null)
            throw new ArgumentException("hatch_set: give pattern, scale, angle_deg, background_color and/or associative.");
        var rows = new List<object>();
        foreach (var e in ents)
        {
            if (e is not Hatch h) throw new ArgumentException($"hatch_set: {H(e.ObjectId)} ({DxfOrName(e.ObjectId)}) is not a hatch.");
            if (pattern != null)
            {
                try { h.SetHatchPattern(HatchPatternType.PreDefined, pattern.ToUpperInvariant()); }
                catch (Exception ex) { throw new ArgumentException($"hatch_set: pattern '{pattern}' not found in acad.pat / acadiso.pat ({ex.Message})."); }
            }
            // scale and angle after the pattern: SetHatchPattern rebuilds the pattern lines with the current values
            if (scale != null && !SameName(h.PatternName, "SOLID")) h.PatternScale = scale.Value;
            if (angle != null && !SameName(h.PatternName, "SOLID")) h.PatternAngle = angle.Value;
            if (scale != null || angle != null)
                try { h.SetHatchPattern(h.PatternType, h.PatternName); } catch { /* keep */ }
            if (background != null) h.BackgroundColor = background;
            if (associative == false) h.Associative = false;
            else if (associative == true && !h.Associative) c.Warn($"hatch_set: {H(h.ObjectId)} is not associative and cannot be made so without its boundary objects.");
            h.EvaluateHatch(true);
            rows.Add(new { handle = H(h.ObjectId), pattern = h.PatternName, scale = R3(h.PatternScale), angleDeg = Deg(h.PatternAngle), area = Safe(() => R3(h.Area)) });
        }
        return new { updated = rows.Count, hatches = rows };
    }

    // ---------------------------------------------------------------- tables

    private static object TableSet(EditContext c, JsonElement p)
    {
        string h = NeedStr(p, "handle");
        var t = c.Tr.GetObject(IdFromHandle(c.Db, h), OpenMode.ForWrite) as Table
                ?? throw new ArgumentException($"table_set: {h} is not an AutoCAD table.");
        var done = new List<string>();
        // structure first (rows / columns), then cell values, so indexes in 'cells' refer to the final layout
        foreach (var e in ArrParam(p, "delete_rows", 50))
        {
            int at = NeedIndex(e, "at", t.Rows.Count - 1), n = WholeParam(e, "count", 1, 1, t.Rows.Count);
            if (!t.CanDeleteRows(at, n)) throw new ArgumentException($"table_set: rows {at}..{at + n - 1} cannot be deleted (a title or merged row?).");
            t.DeleteRows(at, n); done.Add($"deleted {n} row(s) at {at}");
        }
        foreach (var e in ArrParam(p, "insert_rows", 50))
        {
            int at = NeedIndex(e, "at", t.Rows.Count), n = WholeParam(e, "count", 1, 1, 500);
            int from = Math.Clamp(at == 0 ? 0 : at - 1, 0, t.Rows.Count - 1);
            if (PositiveParam(e, "height") is double rh) t.InsertRows(at, rh, n);
            else t.InsertRowsAndInherit(at, from, n);
            done.Add($"inserted {n} row(s) at {at}");
        }
        foreach (var e in ArrParam(p, "delete_columns", 50))
        {
            int at = NeedIndex(e, "at", t.Columns.Count - 1), n = WholeParam(e, "count", 1, 1, t.Columns.Count);
            if (!t.CanDeleteColumns(at, n)) throw new ArgumentException($"table_set: columns {at}..{at + n - 1} cannot be deleted.");
            t.DeleteColumns(at, n); done.Add($"deleted {n} column(s) at {at}");
        }
        foreach (var e in ArrParam(p, "insert_columns", 50))
        {
            int at = NeedIndex(e, "at", t.Columns.Count), n = WholeParam(e, "count", 1, 1, 100);
            int from = Math.Clamp(at == 0 ? 0 : at - 1, 0, t.Columns.Count - 1);
            if (PositiveParam(e, "width") is double cw) t.InsertColumns(at, cw, n);
            else t.InsertColumnsAndInherit(at, from, n);
            done.Add($"inserted {n} column(s) at {at}");
        }
        var widths = NumList(p, "column_widths", 200);
        for (int i = 0; i < widths.Count && i < t.Columns.Count; i++) if (widths[i] > 0) t.Columns[i].Width = widths[i];
        if (widths.Count > 0) done.Add("column widths");
        if (PositiveParam(p, "row_height") is double rhAll) { for (int r = 0; r < t.Rows.Count; r++) t.Rows[r].Height = rhAll; done.Add("row height"); }
        int cells = 0;
        foreach (var e in ArrParam(p, "cells", 5000))
        {
            int r = NeedIndex(e, "row", t.Rows.Count - 1), col = NeedIndex(e, "column", t.Columns.Count - 1);
            var cell = t.Cells[r, col];
            if (e.TryGetProperty("text", out var tx) && tx.ValueKind != JsonValueKind.Null) cell.TextString = Text(tx);
            if (PositiveParam(e, "height") is double th) cell.TextHeight = th;
            if (StrParam(e, "alignment") is string) cell.Alignment = EnumParam(e, "alignment", CellAlignment.MiddleCenter);
            cells++;
        }
        if (cells > 0) done.Add($"{cells} cell(s)");
        if (PositiveParam(p, "text_height") is double all)
        {
            for (int r = 0; r < t.Rows.Count; r++) for (int col = 0; col < t.Columns.Count; col++) t.Cells[r, col].TextHeight = all;
            done.Add("text height");
        }
        if (done.Count == 0) throw new ArgumentException("table_set: give cells, insert_rows, delete_rows, insert_columns, delete_columns, column_widths, row_height and/or text_height.");
        t.GenerateLayout();
        return new { handle = h, done, rows = t.Rows.Count, columns = t.Columns.Count };
    }
}
