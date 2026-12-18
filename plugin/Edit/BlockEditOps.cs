namespace C3dMcpBridge;

/// <summary>
/// Full editing of existing blocks (0.31): the definition's properties and attribute definitions with ATTSYNC-style
/// update of every reference (block_edit), redefinition from drawing objects (block_define if_exists replace), swapping
/// the block of references (block_replace), deleting a block (block_delete), and the look of one reference's attributes
/// (attribute_set properties). Drawing into a block is the 'in_block' parameter of the draw_* operations (EditContext.Space);
/// entity_* operations already work on a definition's entities by the handles list_entities block=... returns. Every
/// definition changed in a batch has its references (and a dynamic block's anonymous copies) refreshed before the commit.
/// </summary>
internal static class BlockEditOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["block_edit"] = BlockEdit;
        ops["block_replace"] = BlockReplace;
        ops["block_delete"] = BlockDelete;
    }

    /// <summary>A block definition by name that may be edited: not a layout, an xref, an xref-dependent or an anonymous block.</summary>
    internal static BlockTableRecord Definition(EditContext c, string name, string op, OpenMode mode = OpenMode.ForWrite)
    {
        var bt = (BlockTable)c.Tr.GetObject(c.Db.BlockTableId, OpenMode.ForRead);
        if (!bt.Has(name)) throw new ArgumentException($"{op}: block '{name}' is not defined in this drawing. Use list_blocks.");
        var def = (BlockTableRecord)c.Tr.GetObject(bt[name], mode);
        if (def.IsLayout) throw new ArgumentException($"{op}: '{name}' is a layout, not a block.");
        if (def.IsFromExternalReference || def.IsDependent) throw new ArgumentException($"{op}: '{name}' belongs to an xref; edit it in its own drawing.");
        if (def.IsAnonymous || def.Name.StartsWith("*")) throw new ArgumentException($"{op}: '{name}' is an anonymous block; edit the named block it comes from.");
        return def;
    }

    // ---------------------------------------------------------------- references

    /// <summary>
    /// Would a reference of block 'inserted' placed inside block 'host' make a block contain itself? True when they are
    /// the same block or when 'inserted' already holds 'host' at any depth (nested references, dynamic copies included).
    /// AutoCAD's INSERT refuses that; the API does not, and a self-containing definition recurses for ever on the next
    /// regen or save (Civil 3D stops responding or crashes, and a saved file is damaged).
    /// </summary>
    internal static bool WouldNestItself(Transaction tr, ObjectId host, ObjectId inserted)
    {
        if (host == inserted) return true;
        var seen = new HashSet<ObjectId>();
        var stack = new Stack<ObjectId>();
        stack.Push(inserted);
        var refClass = Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference));
        while (stack.Count > 0)
        {
            var defId = stack.Pop();
            if (!seen.Add(defId)) continue;
            var def = (BlockTableRecord)tr.GetObject(defId, OpenMode.ForRead);
            foreach (ObjectId id in def)
            {
                if (id.IsErased || !id.ObjectClass.IsDerivedFrom(refClass)) continue;
                var child = ((BlockReference)tr.GetObject(id, OpenMode.ForRead)).BlockTableRecord;
                if (child == host) return true;
                stack.Push(child);
            }
            if (def.IsDynamicBlock)
                foreach (ObjectId anon in def.GetAnonymousBlockIds()) stack.Push(anon);
        }
        return false;
    }


    /// <summary>Every reference of a definition, those of its dynamic (anonymous) copies included.</summary>
    internal static List<ObjectId> References(Transaction tr, BlockTableRecord def)
    {
        var ids = new List<ObjectId>();
        foreach (ObjectId id in def.GetBlockReferenceIds(true, false)) ids.Add(id);
        if (def.IsDynamicBlock)
            foreach (ObjectId anon in def.GetAnonymousBlockIds())
                foreach (ObjectId id in ((BlockTableRecord)tr.GetObject(anon, OpenMode.ForRead)).GetBlockReferenceIds(true, false))
                    ids.Add(id);
        return ids.Distinct().ToList();
    }

    /// <summary>
    /// Called before the batch commits: a dynamic block's anonymous copies are rebuilt from the definition and every
    /// reference of an edited definition is marked changed, so the screen and the saved file show the new content.
    /// </summary>
    internal static void RefreshEdited(EditContext c)
    {
        foreach (var defId in c.EditedBlocks.ToList())
        {
            if (defId.IsErased) continue;
            var def = (BlockTableRecord)c.Tr.GetObject(defId, OpenMode.ForRead);
            if (def.IsDynamicBlock)
            {
                try { def.UpgradeOpen(); def.UpdateAnonymousBlocks(); }
                catch (Exception ex) { c.Warn($"block '{def.Name}': its dynamic copies could not be updated ({ex.Message}); run BATTMAN / BEDIT once in Civil 3D."); }
            }
            foreach (var id in References(c.Tr, def))
            {
                try { ((Entity)c.Tr.GetObject(id, OpenMode.ForWrite)).RecordGraphicsModified(true); }
                catch { /* a reference on a locked layer keeps its old graphics until the next regen */ }
            }
        }
    }

    /// <summary>
    /// ATTSYNC for one reference: attributes whose definition was removed are erased, new definitions get an attribute
    /// with the default value, and every kept attribute takes the definition's look and position again, keeping its value.
    /// renamed maps old tags to new ones, so values follow a renamed definition.
    /// </summary>
    internal static (int Added, int Removed) Sync(EditContext c, BlockReference br, BlockTableRecord def, IReadOnlyDictionary<string, string> renamed)
    {
        var defs = new Dictionary<string, AttributeDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (ObjectId id in def)
            if (c.Tr.GetObject(id, OpenMode.ForRead) is AttributeDefinition ad && !ad.Constant) defs[ad.Tag] = ad;
        int added = 0, removed = 0;
        var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ObjectId id in br.AttributeCollection)
        {
            var ar = (AttributeReference)c.Tr.GetObject(id, OpenMode.ForWrite);
            string tag = renamed.TryGetValue(ar.Tag, out var to) ? to : ar.Tag;
            if (!defs.TryGetValue(tag, out var ad) || !have.Add(tag)) { ar.Erase(); removed++; continue; }
            string value = ar.TextString;
            ar.SetAttributeFromBlock(ad, br.BlockTransform);
            ar.TextString = value;
            try { ar.AdjustAlignment(c.Db); } catch { /* left-aligned text needs none */ }
        }
        foreach (var ad in defs.Values.Where(d => !have.Contains(d.Tag)))
        {
            var ar = new AttributeReference();
            ar.SetAttributeFromBlock(ad, br.BlockTransform);
            ar.TextString = ad.TextString;
            br.AttributeCollection.AppendAttribute(ar);
            c.Tr.AddNewlyCreatedDBObject(ar, true);
            try { ar.AdjustAlignment(c.Db); } catch { }
            added++;
        }
        return (added, removed);
    }

    private static (int References, int Added, int Removed) SyncAll(EditContext c, BlockTableRecord def, IReadOnlyDictionary<string, string> renamed)
    {
        int refs = 0, added = 0, removed = 0;
        foreach (var id in References(c.Tr, def))
        {
            if (c.Tr.GetObject(id, OpenMode.ForWrite) is not BlockReference br) continue;
            var (a, r) = Sync(c, br, def, renamed);
            refs++; added += a; removed += r;
        }
        return (refs, added, removed);
    }

    // ---------------------------------------------------------------- block_edit

    private static object BlockEdit(EditContext c, JsonElement p)
    {
        const string op = "block_edit";
        string name = NeedStr(p, "name");
        var def = Definition(c, name, op);
        var changes = new List<string>();

        if (StrParam(p, "rename") is string newName && !SameName(newName, def.Name))
        {
            CheckSymbolName(newName, "block");
            var bt = (BlockTable)c.Tr.GetObject(c.Db.BlockTableId, OpenMode.ForRead);
            if (bt.Has(newName)) throw new ArgumentException($"{op}: a block named '{newName}' already exists.");
            def.Name = newName;
            changes.Add($"renamed to {newName}");
        }
        if (OptPt(p, "base", op) is Point3d basePt)
        {
            // References keep their insertion point, so their content moves by the change of base point (as in BEDIT).
            def.Origin = basePt;
            changes.Add("base point");
        }
        if (StrParam(p, "description") is string desc) { def.Comments = desc; changes.Add("description"); }
        if (StrParam(p, "units") is string units)
        {
            if (!Enum.TryParse<UnitsValue>(units, true, out var u))
                throw new ArgumentException($"{op}: units must be one of {string.Join(", ", Enum.GetNames(typeof(UnitsValue)))}.");
            def.Units = u;
            changes.Add("units");
        }
        if (BoolParam(p, "explodable") is bool ex) { def.Explodable = ex; changes.Add("explodable"); }
        if (BoolParam(p, "uniform_scale") is bool uni) { def.BlockScaling = uni ? BlockScaling.Uniform : BlockScaling.Any; changes.Add("uniform scale"); }

        // attribute definitions
        var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var attdefs = new Dictionary<string, AttributeDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (ObjectId id in def)
            if (c.Tr.GetObject(id, OpenMode.ForRead) is AttributeDefinition ad) attdefs[ad.Tag] = ad;

        foreach (var tag in Has(p, "remove_attributes") ? StrList(p, "remove_attributes", 500) : new List<string>())
        {
            if (!attdefs.TryGetValue(tag, out var ad)) throw new ArgumentException($"{op}: block '{name}' has no attribute '{tag}' (it has: {string.Join(", ", attdefs.Keys)}).");
            ad.UpgradeOpen(); ad.Erase(); attdefs.Remove(tag);
            changes.Add($"attribute {tag} removed");
        }
        if (Has(p, "edit_attributes"))
        {
            var e = p.GetProperty("edit_attributes");
            if (e.ValueKind != JsonValueKind.Object) throw new ArgumentException($"{op}: edit_attributes is {{TAG: {{...}}, ...}}.");
            foreach (var kv in e.EnumerateObject())
            {
                if (!attdefs.TryGetValue(kv.Name, out var ad)) throw new ArgumentException($"{op}: block '{name}' has no attribute '{kv.Name}' (it has: {string.Join(", ", attdefs.Keys)}).");
                ad.UpgradeOpen();
                string? newTag = AttdefProps(c, ad, kv.Value, $"{op} {kv.Name}", isNew: false);
                if (newTag != null && !SameName(newTag, kv.Name))
                {
                    if (attdefs.ContainsKey(newTag)) throw new ArgumentException($"{op}: block '{name}' already has an attribute '{newTag}'.");
                    attdefs.Remove(kv.Name); attdefs[newTag] = ad; renamed[kv.Name] = newTag;
                }
                changes.Add($"attribute {kv.Name} edited");
            }
        }
        if (Has(p, "add_attributes"))
        {
            var list = p.GetProperty("add_attributes");
            if (list.ValueKind != JsonValueKind.Array) throw new ArgumentException($"{op}: add_attributes is a list of {{tag, ...}}.");
            int i = 0;
            foreach (var spec in list.EnumerateArray())
            {
                i++;
                var ad = new AttributeDefinition();
                ad.SetDatabaseDefaults(c.Db);
                ad.Height = c.Db.Textsize > 0 ? c.Db.Textsize : 2.5;
                string tag = AttdefProps(c, ad, spec, $"{op} add_attributes item {i}", isNew: true)!;
                if (attdefs.ContainsKey(tag)) { ad.Dispose(); throw new ArgumentException($"{op}: block '{name}' already has an attribute '{tag}'."); }
                def.AppendEntity(ad);
                c.Tr.AddNewlyCreatedDBObject(ad, true);
                attdefs[tag] = ad;
                changes.Add($"attribute {tag} added");
            }
        }
        if (changes.Count == 0) throw new ArgumentException($"{op}: nothing to change; give rename, base, description, units, explodable, uniform_scale, add_attributes, edit_attributes or remove_attributes.");

        c.EditedBlocks.Add(def.ObjectId);
        object? sync = null;
        bool attrChanged = changes.Any(s => s.StartsWith("attribute") || s == "base point");
        if (attrChanged && (BoolParam(p, "sync") ?? true))
        {
            var (refs, added, removed) = SyncAll(c, def, renamed);
            sync = new { references = refs, attributesAdded = added, attributesRemoved = removed };
        }
        else if (attrChanged)
            c.Warn($"{op}: sync is false, so existing references of '{def.Name}' keep their old attributes (new inserts get the new ones).");
        return new { block = def.Name, changes, attributes = attdefs.Keys.ToList(), sync };
    }

    /// <summary>Apply an attribute definition spec; returns the tag (new or renamed), or null when the tag is unchanged.</summary>
    private static string? AttdefProps(EditContext c, AttributeDefinition ad, JsonElement s, string what, bool isNew)
    {
        if (s.ValueKind != JsonValueKind.Object) throw new ArgumentException($"{what}: give an object such as {{\"tag\": \"SHEET_NO\", \"prompt\": \"Sheet number\"}}.");
        string? tag = StrParam(s, "tag");
        if (isNew && string.IsNullOrWhiteSpace(tag)) throw new ArgumentException($"{what}: tag is required.");
        if (tag != null)
        {
            tag = tag.Trim().ToUpperInvariant();
            if (tag.Length == 0 || tag.Any(char.IsWhiteSpace)) throw new ArgumentException($"{what}: a tag cannot be empty or contain spaces.");
            ad.Tag = tag;
        }
        if (StrParam(s, "prompt") is string prompt) ad.Prompt = prompt;
        else if (isNew) ad.Prompt = tag!;
        if (Has(s, "default")) ad.TextString = Text(s.GetProperty("default"));
        if (OptPt(s, "at", what) is Point3d at)
        {
            ad.Position = at;
            if (ad.Justify != AttachmentPoint.BaseLeft) ad.AlignmentPoint = at;
        }
        else if (isNew) throw new ArgumentException($"{what}: at ([x, y] in block coordinates) is required.");
        if (DblParam(s, "height") is double h)
        {
            if (!(h > 0)) throw new ArgumentException($"{what}: height must be greater than 0.");
            ad.Height = h;
        }
        if (DblParam(s, "rotation_deg") is double r) ad.Rotation = Rad(r);
        if (DblParam(s, "width_factor") is double wf && wf > 0) ad.WidthFactor = wf;
        if (StrParam(s, "style") is string style) ad.TextStyleId = c.Symbol(c.Db.TextStyleTableId, style, "Text style");
        if (StrParam(s, "layer") is string layer) ad.LayerId = LayerId(c.Db, c.Tr, layer);
        if (Has(s, "color")) ad.Color = EditContext.Aci(s);
        if (StrParam(s, "justify") is string j)
        {
            var map = new Dictionary<string, AttachmentPoint>(StringComparer.OrdinalIgnoreCase)
            {
                ["left"] = AttachmentPoint.BaseLeft, ["center"] = AttachmentPoint.BaseCenter, ["right"] = AttachmentPoint.BaseRight,
                ["middle"] = AttachmentPoint.MiddleCenter, ["top_left"] = AttachmentPoint.TopLeft, ["middle_left"] = AttachmentPoint.MiddleLeft,
                ["top_center"] = AttachmentPoint.TopCenter, ["top_right"] = AttachmentPoint.TopRight, ["middle_right"] = AttachmentPoint.MiddleRight,
                ["bottom_left"] = AttachmentPoint.BottomLeft, ["bottom_center"] = AttachmentPoint.BottomCenter, ["bottom_right"] = AttachmentPoint.BottomRight,
            };
            if (!map.TryGetValue(j, out var jp)) throw new ArgumentException($"{what}: justify must be one of {string.Join(", ", map.Keys)}.");
            var keep = ad.Position;
            ad.Justify = jp;
            if (jp != AttachmentPoint.BaseLeft) ad.AlignmentPoint = keep;
        }
        if (BoolParam(s, "invisible") is bool inv) ad.Invisible = inv;
        if (BoolParam(s, "constant") is bool con) ad.Constant = con;
        if (BoolParam(s, "preset") is bool pre) ad.Preset = pre;
        if (BoolParam(s, "verify") is bool ver) ad.Verifiable = ver;
        if (BoolParam(s, "lock_position") is bool lp) ad.LockPositionInBlock = lp;
        try { ad.AdjustAlignment(c.Db); } catch { }
        return tag;
    }

    // ---------------------------------------------------------------- block_replace

    /// <summary>Swap the block of references for another block, keeping insertion point, scale, rotation, layer and the
    /// values of attributes whose tags both blocks have.</summary>
    private static object BlockReplace(EditContext c, JsonElement p)
    {
        const string op = "block_replace";
        string to = NeedStr(p, "to");
        var target = Definition(c, to, op, OpenMode.ForRead);
        var refs = new List<BlockReference>();
        if (Has(p, "handles"))
        {
            foreach (var e in c.OpenEntities(p))
                refs.Add(e as BlockReference ?? throw new ArgumentException($"{op}: {H(e.ObjectId)} is not a block reference."));
        }
        else
        {
            string from = StrParam(p, "from") ?? throw new ArgumentException($"{op}: give handles (references) or from (every reference of that block).");
            var source = Definition(c, from, op, OpenMode.ForRead);
            if (source.ObjectId == target.ObjectId) throw new ArgumentException($"{op}: from and to are the same block.");
            foreach (var id in References(c.Tr, source)) refs.Add((BlockReference)c.Tr.GetObject(id, OpenMode.ForWrite));
        }
        if (refs.Count == 0) throw new ArgumentException($"{op}: no block references to replace.");
        bool keepValues = BoolParam(p, "keep_values") ?? true;
        var done = new List<string>();
        foreach (var br in refs)
        {
            // A reference that sits inside another definition (from: every reference, nested ones too) must not end up
            // inside a block that contains that definition: 'to' would then contain itself.
            var owner = (BlockTableRecord)c.Tr.GetObject(br.OwnerId, OpenMode.ForRead);
            if (!owner.IsLayout && WouldNestItself(c.Tr, owner.ObjectId, target.ObjectId))
                throw new ArgumentException($"{op}: reference {H(br.ObjectId)} is inside block '{owner.Name}', which '{to}' already contains; " +
                                            "replacing it would make the block contain itself. Leave that reference out (handles).");
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (ObjectId id in br.AttributeCollection)
            {
                var ar = (AttributeReference)c.Tr.GetObject(id, OpenMode.ForWrite);
                if (keepValues) values[ar.Tag] = ar.TextString;
                ar.Erase();
            }
            br.BlockTableRecord = target.ObjectId;
            foreach (ObjectId id in target)
            {
                if (c.Tr.GetObject(id, OpenMode.ForRead) is not AttributeDefinition ad || ad.Constant) continue;
                var ar = new AttributeReference();
                ar.SetAttributeFromBlock(ad, br.BlockTransform);
                if (values.TryGetValue(ad.Tag, out var v)) ar.TextString = v;
                br.AttributeCollection.AppendAttribute(ar);
                c.Tr.AddNewlyCreatedDBObject(ar, true);
                try { ar.AdjustAlignment(c.Db); } catch { }
            }
            done.Add(H(br.ObjectId));
        }
        return new { to = target.Name, replaced = done.Count, handles = done.Take(200).ToList() };
    }

    // ---------------------------------------------------------------- block_delete

    private static object BlockDelete(EditContext c, JsonElement p)
    {
        const string op = "block_delete";
        bool eraseRefs = BoolParam(p, "erase_references") ?? false;
        var deleted = new List<object>();
        foreach (var name in StrList(p, "names", 200))
        {
            var def = Definition(c, name, op);
            var refs = References(c.Tr, def);
            if (refs.Count > 0 && !eraseRefs)
                throw new ArgumentException($"{op}: block '{name}' has {refs.Count} reference(s); pass erase_references: true to erase them too.");
            foreach (var id in refs) c.Tr.GetObject(id, OpenMode.ForWrite).Erase();
            // nested use inside other definitions keeps the definition alive
            var ids = new ObjectIdCollection(new[] { def.ObjectId });
            c.Db.Purge(ids);
            if (ids.Count == 0) throw new ArgumentException($"{op}: block '{name}' is still used (nested in another block or by a dimension / table); it was not deleted.");
            if (def.IsDynamicBlock)
                foreach (ObjectId anon in def.GetAnonymousBlockIds())
                    try { c.Tr.GetObject(anon, OpenMode.ForWrite).Erase(); } catch { /* still used: purge later */ }
            def.Erase();
            deleted.Add(new { block = name, referencesErased = refs.Count });
        }
        return new { deleted };
    }

    // ---------------------------------------------------------------- read: get_block_definition

    public static object GetBlockDefinition(JsonElement p)
    {
        string name = NeedStr(p, "name");
        return WithRead((db, tr) =>
        {
            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (!bt.Has(name)) throw new ArgumentException($"get_block_definition: block '{name}' is not defined. Use list_blocks.");
            var def = (BlockTableRecord)tr.GetObject(bt[name], OpenMode.ForRead);
            var kinds = new SortedDictionary<string, int>();
            var nested = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var atts = new List<object>();
            foreach (ObjectId id in def)
            {
                string dxf = id.ObjectClass.DxfName;
                kinds[dxf] = kinds.TryGetValue(dxf, out int k) ? k + 1 : 1;
                var o = tr.GetObject(id, OpenMode.ForRead);
                if (o is BlockReference nb) nested.Add(Safe(() => ((BlockTableRecord)tr.GetObject(nb.DynamicBlockTableRecord, OpenMode.ForRead)).Name) as string ?? "?");
                if (o is AttributeDefinition ad)
                    atts.Add(new
                    {
                        handle = H(ad.ObjectId), tag = ad.Tag, prompt = ad.Prompt, @default = ad.TextString,
                        at = new[] { R3(ad.Position.X), R3(ad.Position.Y), R3(ad.Position.Z) }, height = R3(ad.Height),
                        rotation_deg = Deg(ad.Rotation), justify = ad.Justify.ToString(), layer = ad.Layer,
                        style = Safe(() => ((TextStyleTableRecord)tr.GetObject(ad.TextStyleId, OpenMode.ForRead)).Name),
                        invisible = ad.Invisible, constant = ad.Constant, preset = ad.Preset, verify = ad.Verifiable,
                        lock_position = ad.LockPositionInBlock, multiline = ad.IsMTextAttributeDefinition,
                    });
            }
            int direct = Safe(() => def.GetBlockReferenceIds(true, false).Count) as int? ?? 0;
            int all = Safe(() => References(tr, def).Count) as int? ?? direct;
            return new
            {
                name = def.Name, handle = H(def.ObjectId), description = def.Comments,
                base_point = new[] { R3(def.Origin.X), R3(def.Origin.Y), R3(def.Origin.Z) },
                units = def.Units.ToString(), explodable = def.Explodable, uniform_scale = def.BlockScaling == BlockScaling.Uniform,
                dynamic = def.IsDynamicBlock, annotative = def.Annotative == AnnotativeStates.True,
                xref = def.IsFromExternalReference, layout = def.IsLayout,
                references = all, entities = kinds, nested_blocks = nested.ToList(), attributes = atts,
                note = "Entities inside: list_entities with block=<name> (block coordinates); change them with the entity_* operations by handle, "
                       + "draw into the block with the draw_* operations' in_block parameter, and block_edit for properties and attributes.",
            };
        });
    }
}
