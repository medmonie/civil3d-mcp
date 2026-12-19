namespace C3dMcpBridge;

/// <summary>Blocks: insert a block (with attribute values), define a block from entities, change attribute values,
/// bring blocks in from another drawing (title blocks), set dynamic block properties.</summary>
internal static class BlockOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["draw_block"] = DrawBlock;
        ops["block_define"] = BlockDefine;
        ops["attribute_set"] = AttributeSet;
        ops["block_import"] = BlockImport;
        ops["title_block_insert"] = TitleBlockInsert;
        ops["dynamic_block_set"] = DynamicBlockSet;
    }

    /// <summary>The 'attributes' parameter: {TAG: value}; tags are case-insensitive.</summary>
    internal static Dictionary<string, string> AttributeValues(JsonElement p)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!Has(p, "attributes")) return values;
        var a = p.GetProperty("attributes");
        if (a.ValueKind != JsonValueKind.Object) throw new ArgumentException("attributes must be an object of TAG: value.");
        foreach (var kv in a.EnumerateObject()) values[kv.Name] = Text(kv.Value);
        return values;
    }

    /// <summary>Create the attribute references of a freshly appended block reference; returns the tags filled.</summary>
    internal static List<string> FillAttributes(EditContext c, BlockReference br, BlockTableRecord def, Dictionary<string, string> values)
    {
        var filled = new List<string>();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ObjectId id in def)
        {
            if (c.Tr.GetObject(id, OpenMode.ForRead) is not AttributeDefinition ad || ad.Constant) continue;
            known.Add(ad.Tag);
            var ar = new AttributeReference();
            ar.SetAttributeFromBlock(ad, br.BlockTransform);
            if (values.TryGetValue(ad.Tag, out var v)) { ar.TextString = v; filled.Add(ad.Tag); }
            br.AttributeCollection.AppendAttribute(ar);
            c.Tr.AddNewlyCreatedDBObject(ar, true);
        }
        foreach (var tag in values.Keys.Where(k => !known.Contains(k)))
            c.Warn($"block '{def.Name}' has no attribute '{tag}' (available: {string.Join(", ", known)}).");
        return filled;
    }

    private static object DrawBlock(EditContext c, JsonElement p)
    {
        string name = NeedStr(p, "name");
        return Insert(c, p, name, NeedPt(p, "at", "draw_block"));
    }

    /// <summary>Insert a defined block into model space or the operation's 'layout', with 'scale', 'rotation_deg' and
    /// 'attributes'.</summary>
    internal static object Insert(EditContext c, JsonElement p, string name, Point3d at)
    {
        var bt = (BlockTable)c.Tr.GetObject(c.Db.BlockTableId, OpenMode.ForRead);
        if (!bt.Has(name)) throw new ArgumentException($"Block '{name}' is not defined in this drawing. Use list_blocks, or block_import.");
        var def = (BlockTableRecord)c.Tr.GetObject(bt[name], OpenMode.ForRead);
        if (def.IsLayout) throw new ArgumentException($"'{name}' is a layout, not a block.");
        if (StrParam(p, "in_block") is string host &&
            (SameName(host, name) || (bt.Has(host) && BlockEditOps.WouldNestItself(c.Tr, bt[host], def.ObjectId))))
            throw new ArgumentException($"a block cannot be inserted into itself: '{name}' is '{host}' or already contains it.");
        double scale = DblParam(p, "scale") ?? 1.0;
        if (Math.Abs(scale) < 1e-12) throw new ArgumentException("scale cannot be zero.");
        var br = new BlockReference(at, def.ObjectId)
        {
            ScaleFactors = new Scale3d(scale),
            Rotation = Rad(DblParam(p, "rotation_deg") ?? 0),
        };
        var id = c.Append(br, p);
        var filled = def.HasAttributeDefinitions ? FillAttributes(c, br, def, AttributeValues(p)) : new List<string>();
        return new { handle = H(id), block = name, layout = StrParam(p, "layout") ?? "Model", attributesFilled = filled };
    }

    private static object BlockDefine(EditContext c, JsonElement p)
    {
        string name = NeedStr(p, "name");
        CheckSymbolName(name, "block");
        var bt = (BlockTable)c.Tr.GetObject(c.Db.BlockTableId, OpenMode.ForWrite);
        string ifExists = Choice(p, "if_exists", "error", "error", "replace");
        var ents = c.OpenEntities(p, plainOnlyFor: "block_define");
        var basePoint = NeedPt(p, "base", "block_define");

        BlockTableRecord def;
        ObjectId defId;
        bool redefined = false;
        if (bt.Has(name))
        {
            if (ifExists != "replace") throw new ArgumentException($"Block '{name}' already exists (pass if_exists: replace to redefine it with these objects).");
            // Redefine in place: every reference shows the new content; attributes are synced to the new definitions.
            def = BlockEditOps.Definition(c, name, "block_define");
            if (ents.Any(e => e.OwnerId == def.ObjectId)) throw new ArgumentException("block_define: the new content cannot come from the block itself.");
            if (ents.OfType<BlockReference>().Any(r => r.BlockTableRecord == def.ObjectId || r.DynamicBlockTableRecord == def.ObjectId))
                throw new ArgumentException($"block_define: the objects include a reference of '{name}' itself.");
            foreach (ObjectId id in def) c.Tr.GetObject(id, OpenMode.ForWrite).Erase();
            def.Origin = basePoint;
            defId = def.ObjectId;
            redefined = true;
        }
        else
        {
            def = new BlockTableRecord { Name = name, Origin = basePoint };
            defId = bt.Add(def);
            c.Tr.AddNewlyCreatedDBObject(def, true);
        }
        // DeepCloneObjects keeps owned sub-objects (attributes of nested block references, polyline vertices). It takes
        // objects of one owner per call, so entities from several spaces are cloned group by group.
        foreach (var group in ents.GroupBy(e => e.OwnerId))
            c.Db.DeepCloneObjects(new ObjectIdCollection(group.Select(e => e.ObjectId).ToArray()), defId, new IdMapping(), false);

        string? inserted = null;
        if (BoolParam(p, "replace_originals") ?? false)
        {
            // the block reference goes where the originals were (a layout's paper space or model space)
            var owners = ents.Select(e => e.OwnerId).Distinct().ToList();
            if (owners.Count != 1) throw new ArgumentException("block_define: replace_originals needs entities from one space (model or one layout).");
            var space = (BlockTableRecord)c.Tr.GetObject(owners[0], OpenMode.ForWrite);
            foreach (var e in ents) e.Erase();
            inserted = H(c.Append(new BlockReference(basePoint, defId), StrParam(p, "layer"), space));
        }
        object? sync = null;
        if (redefined)
        {
            c.EditedBlocks.Add(defId);
            int refs = 0, added = 0, removed = 0;
            foreach (var id in BlockEditOps.References(c.Tr, def))
            {
                if (c.Tr.GetObject(id, OpenMode.ForWrite) is not BlockReference br) continue;
                var (a, r) = BlockEditOps.Sync(c, br, def, new Dictionary<string, string>());
                refs++; added += a; removed += r;
            }
            sync = new { references = refs, attributesAdded = added, attributesRemoved = removed };
        }
        return new { block = name, redefined, entities = ents.Count, insertedHandle = inserted, sync };
    }

    /// <summary>
    /// Attribute values / looks on one block reference (handle), several (handles), or every reference of a block in
    /// model space and on every layout (block). With several references, a reference without one of the tags is
    /// skipped and listed instead of stopping the edit.
    /// </summary>
    private static object AttributeSet(EditContext c, JsonElement p)
    {
        var values = AttributeValues(p);
        var props = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        if (Has(p, "properties"))
        {
            var pr = p.GetProperty("properties");
            if (pr.ValueKind != JsonValueKind.Object) throw new ArgumentException("attribute_set: properties is {TAG: {at, height, rotation_deg, invisible, layer, color, width_factor}}.");
            foreach (var kv in pr.EnumerateObject()) props[kv.Name] = kv.Value;
        }
        if (values.Count == 0 && props.Count == 0) throw new ArgumentException("attribute_set: give attributes {TAG: value} and / or properties {TAG: {...}}.");
        int ways = new[] { Has(p, "handle"), Has(p, "handles"), Has(p, "block") }.Count(b => b);
        if (ways != 1) throw new ArgumentException("attribute_set: give one of handle, handles or block.");
        if (Has(p, "handle"))
        {
            string handle = NeedStr(p, "handle");
            var br = c.OpenByHandle<BlockReference>(p, "a block reference");
            var (changed, styled, missing) = AttributeSetOne(c, br, values, props);
            if (missing.Count > 0) throw new ArgumentException($"attribute_set: block reference {handle} has no attribute(s): {string.Join(", ", missing)}.");
            return new { handle, changed, restyled = styled };
        }
        var refs = new List<BlockReference>();
        if (Has(p, "handles"))
            foreach (var h in StrList(p, "handles", 5000))
                refs.Add(c.Tr.GetObject(IdFromHandle(c.Db, h), OpenMode.ForWrite) as BlockReference
                         ?? throw new ArgumentException($"attribute_set: {h} is not a block reference."));
        else
        {
            string block = NeedStr(p, "block");
            var bt = (BlockTable)c.Tr.GetObject(c.Db.BlockTableId, OpenMode.ForRead);
            if (!bt.Has(block)) throw new ArgumentException($"attribute_set: no block '{block}' in this drawing (list_blocks).");
            var def = (BlockTableRecord)c.Tr.GetObject(bt[block], OpenMode.ForRead);
            var owners = new HashSet<ObjectId> { ModelSpace(c.Db, c.Tr).ObjectId };
            foreach (var lay in PaperLayouts(c.Db, c.Tr)) owners.Add(lay.BlockTableRecordId);
            var ids = def.GetBlockReferenceIds(true, false).Cast<ObjectId>().ToList();
            if (def.IsDynamicBlock)
                foreach (ObjectId anon in def.GetAnonymousBlockIds())
                    ids.AddRange(((BlockTableRecord)c.Tr.GetObject(anon, OpenMode.ForRead)).GetBlockReferenceIds(true, false).Cast<ObjectId>());
            foreach (var id in ids.Distinct())
                if (c.Tr.GetObject(id, OpenMode.ForRead) is BlockReference br && owners.Contains(br.OwnerId)) { br.UpgradeOpen(); refs.Add(br); }
            if (refs.Count == 0) throw new ArgumentException($"attribute_set: block '{block}' has no references in model space or on a layout.");
        }
        var rows = new List<object>();
        var skipped = new List<object>();
        foreach (var br in refs)
        {
            var (changed, styled, missing) = AttributeSetOne(c, br, values, props);
            if (missing.Count > 0) skipped.Add(new { handle = H(br.ObjectId), missingTags = missing });
            if (rows.Count < 500) rows.Add(new { handle = H(br.ObjectId), changed, restyled = styled });
        }
        return new { references = refs.Count, skipped = skipped.Count > 0 ? skipped : null, results = rows };
    }

    private static (List<string> changed, List<string> styled, List<string> missing) AttributeSetOne(
        EditContext c, BlockReference br, Dictionary<string, string> values, Dictionary<string, JsonElement> props)
    {
        var changed = new List<string>();
        var styled = new List<string>();
        foreach (ObjectId id in br.AttributeCollection)
        {
            var ar = (AttributeReference)c.Tr.GetObject(id, OpenMode.ForWrite);
            if (values.TryGetValue(ar.Tag, out var v)) { ar.TextString = v; changed.Add(ar.Tag); }
            if (props.TryGetValue(ar.Tag, out var s))
            {
                // the look of this one reference's attribute; block_edit (or ATTSYNC) puts the definition's look back
                if (s.ValueKind != JsonValueKind.Object) throw new ArgumentException($"attribute_set: properties of {ar.Tag} must be an object.");
                if (OptPt(s, "at", "attribute_set") is Point3d at)
                {
                    if (ar.Justify == AttachmentPoint.BaseLeft) ar.Position = at; else ar.AlignmentPoint = at;
                }
                if (DblParam(s, "height") is double h) { if (!(h > 0)) throw new ArgumentException("attribute_set: height must be greater than 0."); ar.Height = h; }
                if (DblParam(s, "rotation_deg") is double r) ar.Rotation = Rad(r);
                if (DblParam(s, "width_factor") is double wf && wf > 0) ar.WidthFactor = wf;
                if (BoolParam(s, "invisible") is bool inv) ar.Invisible = inv;
                if (StrParam(s, "layer") is string layer) ar.LayerId = LayerId(c.Db, c.Tr, layer);
                if (Has(s, "color")) ar.Color = EditContext.Aci(s);
                try { ar.AdjustAlignment(c.Db); } catch { }
                styled.Add(ar.Tag);
            }
        }
        var missing = values.Keys.Concat(props.Keys).Except(changed.Concat(styled), StringComparer.OrdinalIgnoreCase).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return (changed, styled, missing);
    }

    // ---------------------------------------------------------------- blocks from other drawings

    /// <summary>A drawing file read into a side database (never opened in the editor). Caller disposes.</summary>
    internal static Database ReadSide(string path, string op)
    {
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException($"{op}: path must be a full path such as C:\\Standards\\A1 title.dwg.");
        if (!new[] { ".dwg", ".dwt", ".dxf" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException($"{op}: the file must be a .dwg, .dwt or .dxf.");
        path = FilePolicy.Read(path, op);
        if (!File.Exists(path)) throw new ArgumentException($"{op}: file not found: {path}");
        var side = new Database(false, true);
        try
        {
            if (Path.GetExtension(path).Equals(".dxf", StringComparison.OrdinalIgnoreCase)) side.DxfIn(path, null);
            else side.ReadDwgFile(path, FileOpenMode.OpenForReadAndAllShare, true, "");
            side.CloseInput(true);
            return side;
        }
        catch { side.Dispose(); throw; }
    }

    /// <summary>Copy block definitions (or the whole file as one block) into this drawing; returns the names brought in.</summary>
    internal static List<string> Import(EditContext c, JsonElement p, string op, out List<string> skipped)
    {
        string path = NeedFullPath(p, "path", op);
        bool replace = BoolParam(p, "replace") ?? false;
        var bt = (BlockTable)c.Tr.GetObject(c.Db.BlockTableId, OpenMode.ForRead);
        var names = Has(p, "blocks") ? StrList(p, "blocks", 200) : Has(p, "block") ? new List<string> { NeedStr(p, "block") } : new List<string>();
        var imported = new List<string>();
        skipped = new List<string>();
        using var side = ReadSide(path, op);
        if (names.Count == 0)
        {
            // the whole file becomes one block named after the file (or 'as_block')
            string name = StrParam(p, "as_block") ?? Path.GetFileNameWithoutExtension(path);
            CheckSymbolName(name, "block");
            if (bt.Has(name) && !replace) { skipped.Add(name); return imported; }
            BlockTableRecord def;
            if (bt.Has(name))
            {
                def = (BlockTableRecord)c.Tr.GetObject(bt[name], OpenMode.ForWrite);
                if (def.IsLayout || def.IsFromExternalReference) throw new ArgumentException($"{op}: '{name}' is a layout or an xref, not a block.");
                foreach (ObjectId id in def) c.Tr.GetObject(id, OpenMode.ForWrite).Erase();
            }
            else
            {
                def = new BlockTableRecord { Name = name };
                bt.UpgradeOpen();
                bt.Add(def);
                c.Tr.AddNewlyCreatedDBObject(def, true);
            }
            def.Origin = side.Insbase;
            // the file's model space becomes the block's content (with the blocks, layers and styles it uses)
            var content = new ObjectIdCollection();
            using (var st = side.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in ModelSpace(side, st)) content.Add(id);
                st.Commit();
            }
            if (content.Count > 0)
                side.WblockCloneObjects(content, def.ObjectId, new IdMapping(), DuplicateRecordCloning.Ignore, false);
            imported.Add(name);
            return imported;
        }
        // Layers, text styles and other table records the drawing already has are never changed: everything is cloned
        // with DuplicateRecordCloning.Ignore. A block being replaced is redefined in place (its content swapped), not
        // replaced as a record, because Replace would also overwrite same-named layers and styles.
        var ids = new ObjectIdCollection();
        var redefine = new List<(BlockTableRecord Def, Point3d Origin, ObjectIdCollection Content)>();
        using (var st = side.TransactionManager.StartTransaction())
        {
            var sbt = (BlockTable)st.GetObject(side.BlockTableId, OpenMode.ForRead);
            foreach (var name in names)
            {
                if (!sbt.Has(name)) throw new ArgumentException($"{op}: block '{name}' is not in {Path.GetFileName(path)}.");
                var rec = (BlockTableRecord)st.GetObject(sbt[name], OpenMode.ForRead);
                if (rec.IsLayout) throw new ArgumentException($"{op}: '{name}' is a layout, not a block.");
                if (!bt.Has(rec.Name)) { ids.Add(rec.ObjectId); imported.Add(rec.Name); continue; }
                if (!replace) { skipped.Add(rec.Name); continue; }

                var def = (BlockTableRecord)c.Tr.GetObject(bt[rec.Name], OpenMode.ForWrite);
                if (def.IsLayout || def.IsFromExternalReference) throw new ArgumentException($"{op}: '{rec.Name}' is a layout or an xref, not a block.");
                var content = new ObjectIdCollection();
                foreach (ObjectId id in rec) content.Add(id);
                redefine.Add((def, rec.Origin, content));
                imported.Add(rec.Name);
            }
            st.Commit();
        }
        foreach (var (def, origin, content) in redefine)
        {
            foreach (ObjectId id in def) c.Tr.GetObject(id, OpenMode.ForWrite).Erase();
            def.Origin = origin;
            if (content.Count > 0)
                side.WblockCloneObjects(content, def.ObjectId, new IdMapping(), DuplicateRecordCloning.Ignore, false);
        }
        if (ids.Count > 0)
            side.WblockCloneObjects(ids, c.Db.BlockTableId, new IdMapping(), DuplicateRecordCloning.Ignore, false);
        return imported;
    }

    private static object BlockImport(EditContext c, JsonElement p)
    {
        var imported = Import(c, p, "block_import", out var skipped);
        if (skipped.Count > 0) c.Warn($"block_import: already defined, kept as they are (pass replace: true to redefine): {string.Join(", ", skipped)}");
        return new { imported, alreadyDefined = skipped };
    }

    /// <summary>Title block on a layout: bring it in from a file when 'path' is given, insert it, fill its attributes.</summary>
    private static object TitleBlockInsert(EditContext c, JsonElement p)
    {
        NeedStr(p, "layout");
        string name;
        if (Has(p, "path"))
        {
            var imported = Import(c, p, "title_block_insert", out var skipped);
            name = imported.Concat(skipped).FirstOrDefault()
                   ?? throw new ArgumentException("title_block_insert: nothing was imported.");
        }
        else name = NeedStr(p, "block");
        return Insert(c, p, name, OptPt(p, "at", "title_block_insert") ?? Point3d.Origin);
    }

    // ---------------------------------------------------------------- dynamic blocks

    private static object DynamicBlockSet(EditContext c, JsonElement p)
    {
        string handle = NeedStr(p, "handle");
        var br = c.OpenByHandle<BlockReference>(p, "a block reference");
        if (!br.IsDynamicBlock) throw new ArgumentException($"dynamic_block_set: {handle} is not a dynamic block.");
        if (!Has(p, "properties") || p.GetProperty("properties").ValueKind != JsonValueKind.Object)
            throw new ArgumentException("dynamic_block_set: give properties {name: value}.");
        var props = br.DynamicBlockReferencePropertyCollection.Cast<DynamicBlockReferenceProperty>().ToList();
        var changed = new Dictionary<string, object?>();
        foreach (var kv in p.GetProperty("properties").EnumerateObject())
        {
            var prop = props.FirstOrDefault(x => SameName(x.PropertyName, kv.Name))
                       ?? throw new ArgumentException($"dynamic_block_set: {handle} has no property '{kv.Name}'. Available: {string.Join(", ", props.Where(x => !x.ReadOnly).Select(x => x.PropertyName))}.");
            if (prop.ReadOnly) throw new ArgumentException($"dynamic_block_set: property '{prop.PropertyName}' is read-only.");
            object value = ToPropertyValue(prop, kv.Value);
            var allowed = prop.GetAllowedValues();
            if (allowed.Length > 0 && !allowed.Any(a => Equals(a, value) || SameName(a?.ToString(), value.ToString())))
                throw new ArgumentException($"dynamic_block_set: '{prop.PropertyName}' accepts only: {string.Join(", ", allowed)}.");
            if (allowed.Length > 0) value = allowed.First(a => Equals(a, value) || SameName(a?.ToString(), value.ToString()));
            prop.Value = value;
            changed[prop.PropertyName] = prop.Value;
        }
        return new { handle, changed };
    }

    /// <summary>A JSON value as the type the property already holds (double, short, int or text).</summary>
    private static object ToPropertyValue(DynamicBlockReferenceProperty prop, JsonElement v)
    {
        var current = prop.Value;
        string text = Text(v);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        try
        {
            return current switch
            {
                double => double.Parse(text, inv),
                short => short.Parse(text, inv),
                int => int.Parse(text, inv),
                _ => text,
            };
        }
        catch (FormatException)
        {
            throw new ArgumentException($"dynamic_block_set: '{prop.PropertyName}' needs a {current?.GetType().Name ?? "value"}, not '{text}'.");
        }
    }
}
