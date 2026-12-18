namespace C3dMcpBridge;

/// <summary>
/// File exchange of 0.31: an AutoCAD table to CSV (table_export), the content of another DWG / DXF into this drawing's
/// model space (drawing_import). Files are written after the batch commits, so a dry run or a rolled-back batch leaves
/// none behind.
/// </summary>
internal static class ExchangeOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["table_export"] = TableExport;
        ops["drawing_import"] = DrawingImport;
    }

    // ---------------------------------------------------------------- table -> CSV

    private static object TableExport(EditContext c, JsonElement p)
    {
        const string op = "table_export";
        string path = NeedFullPath(p, "path", op, write: true);
        if (!SameName(Path.GetExtension(path), ".csv") && !SameName(Path.GetExtension(path), ".txt"))
            throw new ArgumentException($"{op}: path must end in .csv or .txt.");
        DocumentOps.CheckWritable(p, op, path);
        string handle = NeedStr(p, "handle");
        var t = c.Tr.GetObject(IdFromHandle(c.Db, handle), OpenMode.ForRead) as Table
                ?? throw new ArgumentException($"{op}: {handle} is not an AutoCAD table (Civil 3D's own pipe / point tables are not; draw one with network_table).");
        char sep = Csv.Delimiter(StrParam(p, "delimiter") ?? ",", "", op);
        bool title = BoolParam(p, "include_title") ?? true;
        int rowsN = t.Rows.Count, colsN = t.Columns.Count;
        var rows = new List<List<string>>();
        for (int r = 0; r < rowsN; r++)
        {
            var row = new List<string>();
            for (int col = 0; col < colsN; col++)
            {
                var cell = t.Cells[r, col];
                // A merged range holds its text in its top-left cell; the other cells of the range are written empty.
                string text = "";
                try
                {
                    var range = cell.GetMergeRange();
                    if (range == null || (range.TopRow == r && range.LeftColumn == col)) text = cell.GetTextString(FormatOption.ForEditing) ?? "";
                }
                catch { try { text = cell.TextString ?? ""; } catch { /* empty */ } }
                row.Add(text);
            }
            if (r == 0 && !title && rowsN > 1 && row.Skip(1).All(string.IsNullOrEmpty)) continue;   // a merged title row
            rows.Add(row);
        }
        c.AfterCommit.Add(() => { Csv.WriteFile(path, rows, sep); Audit.Write(op, new { path, handle, rows = rows.Count }); });
        return new { queued = true, path, handle, rows = rows.Count, columns = colsN, note = "Written after the batch is committed (UTF-8)." };
    }

    // ---------------------------------------------------------------- DWG / DXF content -> model space

    /// <summary>
    /// The model space of another DWG or DXF copied into this drawing's model space as plain objects (not a block), with
    /// the layers, blocks and styles they use; records this drawing already has keep their own settings. Optionally moved
    /// by dx / dy / dz. The import side of drawing_save format dxf; block_import brings a file in as one block instead.
    /// </summary>
    private static object DrawingImport(EditContext c, JsonElement p)
    {
        const string op = "drawing_import";
        string path = NeedFullPath(p, "path", op);
        var move = Displacement(p);
        using var side = BlockOps.ReadSide(path, op);
        var content = new ObjectIdCollection();
        using (var st = side.TransactionManager.StartTransaction())
        {
            foreach (ObjectId id in ModelSpace(side, st)) content.Add(id);
            st.Commit();
        }
        if (content.Count == 0) throw new ArgumentException($"{op}: {Path.GetFileName(path)} has nothing in model space.");
        int max = IntParam(p, "max_objects", 200000, 1, 1000000);
        if (content.Count > max) throw new ArgumentException($"{op}: {Path.GetFileName(path)} has {content.Count} objects; raise max_objects to import them.");
        var map = new IdMapping();
        var ms = SymbolUtilityServices.GetBlockModelSpaceId(c.Db);
        side.WblockCloneObjects(content, ms, map, DuplicateRecordCloning.Ignore, false);
        var added = new List<ObjectId>();
        foreach (IdPair pair in map)
        {
            if (!pair.IsCloned || !pair.IsPrimary || pair.Value.IsNull) continue;
            if (c.Tr.GetObject(pair.Value, OpenMode.ForRead) is Entity e && e.OwnerId == ms) added.Add(pair.Value);
        }
        if (move.Length > 0)
        {
            var m = Matrix3d.Displacement(move);
            foreach (var id in added) ((Entity)c.Tr.GetObject(id, OpenMode.ForWrite)).TransformBy(m);
        }
        string? layer = StrParam(p, "layer");
        if (layer != null)
        {
            var layerId = LayerId(c.Db, c.Tr, layer);
            foreach (var id in added) ((Entity)c.Tr.GetObject(id, OpenMode.ForWrite)).LayerId = layerId;
        }
        int show = IntParam(p, "limit", 200, 0, 5000);
        var types = added.GroupBy(DxfOrName).ToDictionary(g => g.Key, g => g.Count());
        return new
        {
            file = Path.GetFileName(path), objects = added.Count, types, moved = move.Length > 0 ? new[] { R3(move.X), R3(move.Y), R3(move.Z) } : null,
            handles = added.Take(show).Select(H).ToList(), handlesTruncated = added.Count > show,
        };
    }
}
