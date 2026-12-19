namespace C3dMcpBridge;

/// <summary>Layers and existing objects: change properties, move, copy, rotate, scale, erase.</summary>
internal static class ObjectOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["layer_create"] = LayerCreate;
        ops["layer_set"] = LayerSet;
        ops["entity_set"] = EntitySet;
        ops["entity_move"] = EntityMove;
        ops["entity_copy"] = EntityCopy;
        ops["entity_rotate"] = EntityRotate;
        ops["entity_scale"] = EntityScale;
        ops["entity_erase"] = EntityErase;
        ops["object_set"] = ObjectSet;
    }

    // ---------------------------------------------------------------- layers

    private static void ApplyLayerProps(EditContext c, LayerTableRecord l, JsonElement p)
    {
        if (Has(p, "color")) l.Color = EditContext.Aci(p);
        if (BoolParam(p, "on") is bool on) l.IsOff = !on;
        if (BoolParam(p, "frozen") is bool frozen)
        {
            if (frozen && l.ObjectId == c.Db.Clayer) throw new ArgumentException($"Layer '{l.Name}' is the current layer and cannot be frozen.");
            l.IsFrozen = frozen;
        }
        if (BoolParam(p, "locked") is bool locked) l.IsLocked = locked;
        if (BoolParam(p, "plot") is bool plot) l.IsPlottable = plot;
    }

    private static object LayerCreate(EditContext c, JsonElement p)
    {
        string name = NeedStr(p, "name");
        CheckSymbolName(name, "layer");
        var lt = (LayerTable)c.Tr.GetObject(c.Db.LayerTableId, OpenMode.ForRead);
        if (lt.Has(name))
        {
            if (SameName(StrParam(p, "if_exists"), "skip")) return new { layer = name, created = false, note = "already exists" };
            throw new ArgumentException($"Layer '{name}' already exists (pass if_exists:'skip' to accept that, or use layer_set).");
        }
        lt.UpgradeOpen();
        var l = new LayerTableRecord { Name = name };
        ApplyLayerProps(c, l, p);
        lt.Add(l);
        c.Tr.AddNewlyCreatedDBObject(l, true);
        return new { layer = name, created = true };
    }

    /// <summary>One layer (name, can be renamed), or several (names: names and wildcards such as "C-*"), same properties.</summary>
    private static object LayerSet(EditContext c, JsonElement p)
    {
        if (Has(p, "names"))
        {
            if (Has(p, "name") || Has(p, "new_name")) throw new ArgumentException("layer_set: with names give neither name nor new_name (rename one layer at a time).");
            var patterns = StrList(p, "names", 2000);
            var lt = (LayerTable)c.Tr.GetObject(c.Db.LayerTableId, OpenMode.ForRead);
            var hits = new List<LayerTableRecord>();
            var unmatched = new List<string>();
            foreach (var pat in patterns)
            {
                var rx = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(pat).Replace("\\*", ".*").Replace("\\?", ".") + "$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                int before = hits.Count;
                foreach (ObjectId id in lt)
                {
                    var l = (LayerTableRecord)c.Tr.GetObject(id, OpenMode.ForRead);
                    if (l.IsDependent || !rx.IsMatch(l.Name) || hits.Any(h => h.ObjectId == id)) continue;
                    hits.Add(l);
                }
                if (hits.Count == before && !hits.Any(h => rx.IsMatch(h.Name))) unmatched.Add(pat);
            }
            if (hits.Count == 0) throw new ArgumentException($"layer_set: no layer matches {string.Join(", ", patterns)} (xref layers are left out).");
            foreach (var l in hits) { l.UpgradeOpen(); ApplyLayerProps(c, l, p); }
            return new { layers = hits.Count, names = hits.Select(l => l.Name).Take(500).ToList(), unmatched = unmatched.Count > 0 ? unmatched : null };
        }
        string name = NeedStr(p, "name");
        var one = (LayerTableRecord)c.Tr.GetObject(LayerId(c.Db, c.Tr, name), OpenMode.ForWrite);
        if (one.IsDependent) throw new InvalidOperationException($"Layer '{name}' belongs to an xref and cannot be changed here.");
        ApplyLayerProps(c, one, p);
        if (StrParam(p, "new_name") is string newName)
        {
            if (name == "0") throw new ArgumentException("Layer 0 cannot be renamed.");
            CheckSymbolName(newName, "layer");
            one.Name = newName;
        }
        return new { layer = one.Name, updated = true };
    }

    // ---------------------------------------------------------------- any entity

    /// <summary>A linetype by name, loaded from the standard linetype files when the drawing does not have it yet.</summary>
    internal static ObjectId LinetypeId(EditContext c, string name)
    {
        var table = (LinetypeTable)c.Tr.GetObject(c.Db.LinetypeTableId, OpenMode.ForRead);
        if (table.Has(name)) return table[name];
        foreach (var file in new[] { "acadiso.lin", "acad.lin" })
        {
            try { c.Db.LoadLineTypeFile(name, file); break; } catch { /* not in this file */ }
        }
        table = (LinetypeTable)c.Tr.GetObject(c.Db.LinetypeTableId, OpenMode.ForRead);
        return table.Has(name) ? table[name] : throw new ArgumentException($"Linetype '{name}' is not loaded and was not found in acadiso.lin / acad.lin.");
    }

    private static object EntitySet(EditContext c, JsonElement p)
    {
        var ents = c.OpenEntities(p);
        ObjectId? layer = StrParam(p, "layer") is string ? c.Layer(p) : null;
        Autodesk.AutoCAD.Colors.Color? color = p.TryGetProperty("color", out var cv) && cv.ValueKind != JsonValueKind.Null ? PropValues.Color(cv, "color") : null;
        ObjectId? linetype = StrParam(p, "linetype") is string lt
            ? (SameName(lt, "bylayer") ? SymbolUtilityServices.GetLinetypeByLayerId(c.Db) : SameName(lt, "byblock") ? SymbolUtilityServices.GetLinetypeByBlockId(c.Db) : LinetypeId(c, lt))
            : null;
        LineWeight? lineweight = p.TryGetProperty("lineweight", out var lw) && lw.ValueKind != JsonValueKind.Null ? PropValues.LineWeight(lw, "lineweight") : null;
        double? ltscale = PositiveParam(p, "linetype_scale");
        Autodesk.AutoCAD.Colors.Transparency? transparency = p.TryGetProperty("transparency", out var tv) && tv.ValueKind != JsonValueKind.Null ? PropValues.Transparency(tv, "transparency") : null;
        string? plotStyle = StrParam(p, "plot_style");
        if (layer == null && color == null && linetype == null && lineweight == null && ltscale == null && transparency == null && plotStyle == null)
            throw new ArgumentException("entity_set: give layer, color, linetype, lineweight, linetype_scale, transparency and/or plot_style.");
        if (plotStyle != null && c.Db.PlotStyleMode)
            throw new ArgumentException("entity_set: this drawing uses colour-dependent plot styles (CTB); plot_style needs a named-plot-style (STB) drawing.");
        foreach (var e in ents)
        {
            if (layer != null) e.LayerId = layer.Value;
            if (color != null) e.Color = color;
            if (linetype != null) e.LinetypeId = linetype.Value;
            if (lineweight != null) e.LineWeight = lineweight.Value;
            if (ltscale != null) e.LinetypeScale = ltscale.Value;
            if (transparency != null) e.Transparency = transparency.Value;
            if (plotStyle != null)
            {
                try { e.PlotStyleName = plotStyle; }
                catch (Exception ex) { throw new ArgumentException($"entity_set: plot style '{plotStyle}' cannot be used ({ex.Message})."); }
            }
        }
        return new { updated = ents.Count };
    }

    private static object EntityMove(EditContext c, JsonElement p)
    {
        var v = Displacement(p);
        if (v.Length < 1e-12) throw new ArgumentException("entity_move: give a non-zero dx, dy and/or dz.");
        var ents = c.OpenEntities(p);
        var m = Matrix3d.Displacement(v);
        foreach (var e in ents) e.TransformBy(m);
        return new { moved = ents.Count, by = new[] { v.X, v.Y, v.Z } };
    }

    private static object EntityErase(EditContext c, JsonElement p)
    {
        var ents = c.OpenEntities(p);
        var types = ents.GroupBy(e => DxfOrName(e.ObjectId)).Select(g => new { type = g.Key, count = g.Count() }).ToList();
        foreach (var e in ents) e.Erase();
        return new { erased = ents.Count, types };
    }

    // ---------------------------------------------------------------- plain AutoCAD entities only

    private static object EntityCopy(EditContext c, JsonElement p)
    {
        var ents = c.OpenEntities(p, plainOnlyFor: "entity_copy");
        var m = Matrix3d.Displacement(Displacement(p));
        // DeepCloneObjects, not Entity.Clone(): Clone() leaves out owned sub-objects (a block reference's attributes, the
        // vertices of 2D/3D polylines) and the copy went to model space even when the original was on a layout.
        var handles = new List<string>();
        foreach (var group in ents.GroupBy(e => e.OwnerId))
        {
            var map = new IdMapping();
            c.Db.DeepCloneObjects(new ObjectIdCollection(group.Select(e => e.ObjectId).ToArray()), group.Key, map, false);
            foreach (var e in group)
            {
                var copy = (Entity)c.Tr.GetObject(map[e.ObjectId].Value, OpenMode.ForWrite);
                copy.TransformBy(m);
                handles.Add(H(copy.ObjectId));
            }
        }
        return new { copied = handles.Count, handles };
    }

    private static object EntityRotate(EditContext c, JsonElement p)
    {
        var ents = c.OpenEntities(p, plainOnlyFor: "entity_rotate");
        var m = Matrix3d.Rotation(Rad(NeedDbl(p, "angle_deg")), Vector3d.ZAxis, NeedPt(p, "base", "entity_rotate"));
        foreach (var e in ents) e.TransformBy(m);
        return new { rotated = ents.Count };
    }

    private static object EntityScale(EditContext c, JsonElement p)
    {
        var ents = c.OpenEntities(p, plainOnlyFor: "entity_scale");
        var m = Matrix3d.Scaling(NeedPositive(p, "factor"), NeedPt(p, "base", "entity_scale"));
        foreach (var e in ents) e.TransformBy(m);
        return new { scaled = ents.Count };
    }

    // ---------------------------------------------------------------- Civil 3D objects: rename / describe / restyle

    private static CivilDb.Entity FindCivil(EditContext c, JsonElement p, string kind, string name) => kind switch
    {
        "alignment" => FindAlignment(c.Civ, c.Tr, name, OpenMode.ForWrite),
        "profile" => FindProfile(c.Tr, FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment")), name, OpenMode.ForWrite),
        "surface" => FindSurface(c.Civ, c.Tr, name, OpenMode.ForWrite),
        "corridor" => FindCorridor(c.Civ, c.Tr, name, OpenMode.ForWrite),
        "assembly" => FindAssembly(c.Civ, c.Tr, name, OpenMode.ForWrite),
        "pipe_network" => FindPipeNetwork(c.Civ, c.Tr, name, OpenMode.ForWrite),
        _ => FindPressureNetwork(c.Civ, c.Tr, name, OpenMode.ForWrite),
    };

    /// <summary>One Civil 3D object (name), or several of one kind (names) with the same description / style / layer.</summary>
    private static object ObjectSet(EditContext c, JsonElement p)
    {
        string kind = Choice(p, "kind", "", "alignment", "profile", "surface", "corridor", "assembly", "pipe_network", "pressure_network");
        if (Has(p, "names"))
        {
            if (Has(p, "name") || Has(p, "new_name")) throw new ArgumentException("object_set: with names give neither name nor new_name (rename one object at a time).");
            var results = new List<object>();
            foreach (var n in StrList(p, "names", 2000).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var (nm, h, ch) = ObjectSetOne(c, p, kind, n);
                results.Add(new { name = nm, handle = h, changed = ch });
            }
            return new { kind, objects = results.Count, results };
        }
        var (name, handle, changed) = ObjectSetOne(c, p, kind, NeedStr(p, "name"));
        return new { kind, name, handle, changed };
    }

    private static (string name, string handle, List<string> changed) ObjectSetOne(EditContext c, JsonElement p, string kind, string name)
    {
        var e = FindCivil(c, p, kind, name);
        var changed = new List<string>();
        if (StrParam(p, "description") is string d) { e.Description = d; changed.Add("description"); }
        if (StrParam(p, "style") is string s)
        {
            // Surfaces only take their style by ID (setting StyleName throws "need to override property StyleName"); an
            // assembly style is checked here too, so an unknown name is refused instead of failing inside Civil 3D.
            if (kind is "surface" or "assembly") e.StyleId = Styles.Id(Styles.Collection(c.Civ, kind), s, kind + " style");
            else e.StyleName = s;
            changed.Add("style");
        }
        if (StrParam(p, "layer") is string) { e.LayerId = c.Layer(p); changed.Add("layer"); }
        if (StrParam(p, "new_name") is { Length: > 0 } newName) { e.Name = newName; changed.Add("name"); }
        if (changed.Count == 0) throw new ArgumentException("object_set: give new_name, description, style and/or layer.");
        return (e.Name, H(e.ObjectId), changed);
    }
}
