namespace C3dMcpBridge;

/// <summary>
/// COGO points in bulk (CogoPointCollection's collection setters, one call for every chosen point), renumbering,
/// point group settings and description key parameters.
/// </summary>
internal static class PointOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["cogo_points_edit"] = CogoPointsEdit;
        ops["points_renumber"] = PointsRenumber;
        ops["point_group_set"] = PointGroupSet;
        ops["description_key_delete"] = DescriptionKeyDelete;
        ops["description_key_order"] = DescriptionKeyOrder;
    }

    private const int MaxPoints = 100000;

    // ---------------------------------------------------------------- choosing points

    /// <summary>A point group by name (case-insensitive), or null.</summary>
    internal static CivilDb.PointGroup? TryGroup(EditContext c, string name, OpenMode mode = OpenMode.ForRead)
    {
        foreach (ObjectId id in c.Civ.PointGroups)
        {
            var g = (CivilDb.PointGroup)c.Tr.GetObject(id, OpenMode.ForRead);
            if (SameName(g.Name, name)) { if (mode == OpenMode.ForWrite) g.UpgradeOpen(); return g; }
        }
        return null;
    }

    internal static CivilDb.PointGroup NeedGroup(EditContext c, string name, string op, OpenMode mode = OpenMode.ForRead) =>
        TryGroup(c, name, mode) ?? throw new ArgumentException($"{op}: no point group '{name}' (list_point_groups).");

    /// <summary>
    /// Point numbers from a JSON list: whole numbers, or text ranges such as "1-100" (max <see cref="MaxPoints"/>).
    /// </summary>
    internal static List<uint> NumberList(JsonElement p, string name, string op)
    {
        var result = new List<uint>();
        foreach (var e in ArrParam(p, name, MaxPoints))
        {
            if (e.ValueKind == JsonValueKind.Number && e.TryGetUInt32(out var n) && n > 0) { result.Add(n); continue; }
            if (e.ValueKind == JsonValueKind.String)
            {
                foreach (var part in (e.GetString() ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0))
                {
                    var ab = part.Split('-').Select(x => x.Trim()).ToArray();
                    if (ab.Length == 1 && uint.TryParse(ab[0], out var one) && one > 0) { result.Add(one); continue; }
                    if (ab.Length == 2 && uint.TryParse(ab[0], out var a) && uint.TryParse(ab[1], out var b) && a > 0 && b >= a)
                    {
                        if (b - a + 1 + (long)result.Count > MaxPoints) throw new ArgumentException($"{op}: more than {MaxPoints} point numbers.");
                        for (uint k = a; k <= b; k++) result.Add(k);
                        continue;
                    }
                    throw new ArgumentException($"{op}: '{part}' in {name} is not a point number or a range like 1-100.");
                }
                continue;
            }
            throw new ArgumentException($"{op}: {name} takes point numbers (positive whole numbers) or ranges like \"1-100\".");
        }
        if (result.Count > MaxPoints) throw new ArgumentException($"{op}: more than {MaxPoints} point numbers.");
        return result;
    }

    /// <summary>
    /// The points an operation works on: 'numbers' (list / ranges), 'point_group' (its points) and / or all: true.
    /// Every number given must exist. Returned in point-number order, without duplicates.
    /// </summary>
    internal static List<ObjectId> SelectPoints(EditContext c, JsonElement p, string op)
    {
        var ids = new Dictionary<uint, ObjectId>();
        bool any = false;
        if (BoolParam(p, "all") == true)
        {
            any = true;
            foreach (ObjectId id in c.Civ.CogoPoints)
                ids[((CivilDb.CogoPoint)c.Tr.GetObject(id, OpenMode.ForRead)).PointNumber] = id;
        }
        if (StrParam(p, "point_group") is { Length: > 0 } group)
        {
            any = true;
            var g = NeedGroup(c, group, op);
            foreach (uint n in g.GetPointNumbers())
                if (!ids.ContainsKey(n)) ids[n] = c.Civ.CogoPoints.GetPointByPointNumber(n);
        }
        if (Has(p, "numbers"))
        {
            any = true;
            var missing = new List<uint>();
            foreach (var n in NumberList(p, "numbers", op))
            {
                if (ids.ContainsKey(n)) continue;
                if (!c.Civ.CogoPoints.Contains(n)) { missing.Add(n); continue; }
                ids[n] = c.Civ.CogoPoints.GetPointByPointNumber(n);
            }
            if (missing.Count > 0)
                throw new ArgumentException($"{op}: no COGO point number(s) {string.Join(", ", missing.Take(20))}{(missing.Count > 20 ? ", ..." : "")} ({missing.Count} missing).");
        }
        if (!any) throw new ArgumentException($"{op}: choose the points with numbers, point_group and / or all: true.");
        if (ids.Count > MaxPoints) throw new ArgumentException($"{op}: {ids.Count} points; the limit is {MaxPoints} per operation.");
        return ids.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();
    }

    private static List<uint> Numbers(EditContext c, IEnumerable<ObjectId> ids) =>
        ids.Select(id => ((CivilDb.CogoPoint)c.Tr.GetObject(id, OpenMode.ForRead)).PointNumber).ToList();

    // ---------------------------------------------------------------- bulk edit

    /// <summary>
    /// One set of values for many COGO points, each through CogoPointCollection's collection setter. Setters that
    /// report the points they changed (elevation from a surface, for one) list the ones they could not change.
    /// </summary>
    private static object CogoPointsEdit(EditContext c, JsonElement p)
    {
        const string op = "cogo_points_edit";
        var ids = SelectPoints(c, p, op);
        if (ids.Count == 0) throw new ArgumentException($"{op}: the selection holds no points.");
        var pts = c.Civ.CogoPoints;
        var done = new Dictionary<string, object>();
        var notChanged = new Dictionary<string, List<uint>>();
        void Track(string what, ObjectIdCollection changed)
        {
            done[what] = changed.Count;
            if (changed.Count == ids.Count) return;
            var ok = new HashSet<ObjectId>(changed.Cast<ObjectId>());
            notChanged[what] = Numbers(c, ids.Where(id => !ok.Contains(id))).Take(100).ToList();
        }

        int elevationWays = new[] { Has(p, "elevation"), Has(p, "elevation_offset"), Has(p, "elevation_from_surface") }.Count(b => b);
        if (elevationWays > 1) throw new ArgumentException($"{op}: give one of elevation, elevation_offset, elevation_from_surface.");

        // Unlock first so the other setters can change locked points; lock last.
        bool? locked = BoolParam(p, "locked");
        if (locked == false) Track("unlocked", pts.SetIsLocked(ids, false));

        if (DblParam(p, "elevation") is double z) Track("elevation", pts.SetElevation(ids, z));
        if (DblParam(p, "elevation_offset") is double dz) Track("elevationOffset", pts.SetElevationByOffset(ids, dz));
        if (StrParam(p, "elevation_from_surface") is { Length: > 0 } sname)
            Track("elevationFromSurface", pts.SetElevationBySurface(ids, FindSurface(c.Civ, c.Tr, sname).ObjectId));
        if (StrParam(p, "raw_description") is string raw) Track("rawDescription", pts.SetRawDescription(ids, raw));
        if (StrParam(p, "description_format") is string fmt) Track("descriptionFormat", pts.SetDescriptionFormat(ids, fmt));
        if (StrParam(p, "style") is { Length: > 0 } st)
            Track("style", pts.SetStyleId(ids, Styles.Id(c.Civ.Styles.PointStyles, st, "point style")));
        if (StrParam(p, "label_style") is { Length: > 0 } ls)
            Track("labelStyle", pts.SetLabelStyleId(ids, Styles.Id(c.Civ.Styles.LabelStyles.PointLabelStyles.LabelStyles, ls, "point label style")));
        if (DblParam(p, "marker_rotation_deg") is double mr) Track("markerRotation", pts.SetMarkerRotation(ids, Rad(mr)));
        if (DblParam(p, "label_rotation_deg") is double lr) Track("labelRotation", pts.SetLabelRotation(ids, Rad(lr)));
        if (PositiveParam(p, "scale_xy") is double sxy) Track("scaleXY", pts.SetScaleXY(ids, sxy));
        if (PositiveParam(p, "scale_z") is double sz) Track("scaleZ", pts.SetScaleZ(ids, sz));
        if (BoolParam(p, "tooltips") is bool tt) Track("tooltips", pts.SetShowTooltips(ids, tt));

        // No collection setter: per point, in the same transaction.
        string? layer = StrParam(p, "layer");
        ObjectId layerId = layer is { Length: > 0 } ? LayerId(c.Db, c.Tr, layer) : ObjectId.Null;
        bool? labelVisible = BoolParam(p, "label_visible"), labelPinned = BoolParam(p, "label_pinned");
        bool applyKeys = BoolParam(p, "apply_description_keys") == true;
        string? reset = Has(p, "reset_labels") ? Choice(p, "reset_labels", "all", "all", "location", "rotation") : null;
        bool clearOverrides = BoolParam(p, "clear_label_overrides") == true;
        if (!layerId.IsNull || labelVisible != null || labelPinned != null || applyKeys || reset != null || clearOverrides)
        {
            int n = 0;
            foreach (var id in ids)
            {
                var cp = (CivilDb.CogoPoint)c.Tr.GetObject(id, OpenMode.ForWrite);
                if (!layerId.IsNull) cp.LayerId = layerId;
                if (labelVisible is bool v) cp.IsLabelVisible = v;
                if (labelPinned is bool pin) cp.IsLabelPinned = pin;
                if (applyKeys) cp.ApplyDescriptionKeys();
                if (clearOverrides) cp.ClearAllLabelTextComponentOverrides();
                switch (reset)
                {
                    case "all": cp.ResetLabel(); break;
                    case "location": cp.ResetLabelLocation(); break;
                    case "rotation": cp.ResetLabelRotation(); break;
                }
                n++;
            }
            if (!layerId.IsNull) done["layer"] = n;
            if (labelVisible != null) done["labelVisible"] = n;
            if (labelPinned != null) done["labelPinned"] = n;
            if (applyKeys) done["descriptionKeysApplied"] = n;
            if (clearOverrides) done["labelOverridesCleared"] = n;
            if (reset != null) done["labelsReset"] = n;
        }

        if (locked == true) Track("locked", pts.SetIsLocked(ids, true));
        if (done.Count == 0)
            throw new ArgumentException($"{op}: give at least one value to set (elevation, elevation_offset, elevation_from_surface, raw_description, " +
                                        "description_format, style, label_style, layer, marker_rotation_deg, label_rotation_deg, scale_xy, scale_z, " +
                                        "locked, tooltips, label_visible, label_pinned, apply_description_keys, reset_labels, clear_label_overrides).");
        var nums = Numbers(c, ids);
        return new { points = ids.Count, firstNumber = nums.First(), lastNumber = nums.Last(), done,
                     notChanged = notChanged.Count > 0 ? notChanged : null,
                     note = notChanged.Count > 0 ? "notChanged lists up to 100 point numbers per setting that Civil 3D did not change (outside the surface, locked, ...)." : null };
    }

    // ---------------------------------------------------------------- renumber

    /// <summary>
    /// Renumber COGO points: by an offset, sequentially from a start number, or from an explicit map. Points of the
    /// selection move out of each other's way first (through free numbers above the highest), so swaps and shifts
    /// within the selection work. A target number held by a point outside the selection is refused, or with
    /// on_conflict: next the point takes the next free number (Civil 3D's UseNext).
    /// </summary>
    private static object PointsRenumber(EditContext c, JsonElement p)
    {
        const string op = "points_renumber";
        var pts = c.Civ.CogoPoints;
        var plan = new List<(ObjectId id, uint from, uint to)>();
        int ways = new[] { Has(p, "offset"), Has(p, "start"), Has(p, "map") }.Count(b => b);
        if (ways != 1) throw new ArgumentException($"{op}: give exactly one of offset, start or map.");
        if (Has(p, "map"))
        {
            if (!p.TryGetProperty("map", out var map) || map.ValueKind != JsonValueKind.Object)
                throw new ArgumentException($"{op}: map is {{\"old number\": new number, ...}}.");
            foreach (var kv in map.EnumerateObject())
            {
                if (!uint.TryParse(kv.Name, out var from) || from == 0) throw new ArgumentException($"{op}: map key '{kv.Name}' is not a point number.");
                if (kv.Value.ValueKind != JsonValueKind.Number || !kv.Value.TryGetUInt32(out var to) || to == 0)
                    throw new ArgumentException($"{op}: map value for {from} must be a positive whole number.");
                if (!pts.Contains(from)) throw new ArgumentException($"{op}: no COGO point number {from}.");
                plan.Add((pts.GetPointByPointNumber(from), from, to));
            }
            if (plan.Count > MaxPoints) throw new ArgumentException($"{op}: more than {MaxPoints} points.");
        }
        else
        {
            var ids = SelectPoints(c, p, op);
            var nums = Numbers(c, ids);
            if (Has(p, "offset"))
            {
                long off = (long)NeedDbl(p, "offset");
                if (off != NeedDbl(p, "offset")) throw new ArgumentException($"{op}: offset must be a whole number.");
                for (int i = 0; i < ids.Count; i++)
                {
                    long to = nums[i] + off;
                    if (to < 1 || to > uint.MaxValue - 1) throw new ArgumentException($"{op}: point {nums[i]} + {off} is not a valid point number.");
                    plan.Add((ids[i], nums[i], (uint)to));
                }
            }
            else
            {
                long start = (long)NeedDbl(p, "start");
                long step = (long)(DblParam(p, "step") ?? 1);
                if (start < 1 || step < 1) throw new ArgumentException($"{op}: start and step must be positive whole numbers.");
                for (int i = 0; i < ids.Count; i++)
                {
                    long to = start + i * step;
                    if (to > uint.MaxValue - 1) throw new ArgumentException($"{op}: numbers run past the largest point number.");
                    plan.Add((ids[i], nums[i], (uint)to));
                }
            }
        }
        plan = plan.Where(x => x.from != x.to).ToList();
        if (plan.Count == 0) return new { renumbered = 0, note = "Every point already has its target number." };
        var dupTargets = plan.GroupBy(x => x.to).Where(g => g.Count() > 1).Select(g => g.Key).Take(20).ToList();
        if (dupTargets.Count > 0) throw new ArgumentException($"{op}: several points would get number(s) {string.Join(", ", dupTargets)}.");

        bool useNext = Choice(p, "on_conflict", "error", "error", "next") == "next";
        var moving = new HashSet<uint>(plan.Select(x => x.from));
        var blocked = plan.Where(x => !moving.Contains(x.to) && pts.Contains(x.to)).Select(x => x.to).ToList();
        if (blocked.Count > 0 && !useNext)
            throw new ArgumentException($"{op}: number(s) {string.Join(", ", blocked.Take(20))}{(blocked.Count > 20 ? ", ..." : "")} belong to points outside " +
                                        "the selection. Choose other numbers, or pass on_conflict: next to give those points the next free number.");

        // Phase 1: every moving point to a free number above the highest in the drawing.
        uint top = 0;
        foreach (ObjectId id in pts) top = Math.Max(top, ((CivilDb.CogoPoint)c.Tr.GetObject(id, OpenMode.ForRead)).PointNumber);
        top = Math.Max(top, plan.Max(x => x.to));
        if ((ulong)top + (ulong)plan.Count >= uint.MaxValue) throw new ArgumentException($"{op}: no room above point {top} to renumber through.");
        for (int i = 0; i < plan.Count; i++) pts.SetPointNumber(plan[i].id, top + 1 + (uint)i);
        // Phase 2: to the targets.
        var moved = new List<object>();
        int bumped = 0;
        foreach (var (id, from, to) in plan)
        {
            uint got;
            if (pts.Contains(to))
            {
                var cp = (CivilDb.CogoPoint)c.Tr.GetObject(id, OpenMode.ForWrite);
                got = cp.Renumber(to, CivilDb.PointNumberResolveType.UseNext);
                bumped++;
            }
            else { pts.SetPointNumber(id, to); got = to; }
            if (moved.Count < 200) moved.Add(new { from, to = got });
        }
        return new { renumbered = plan.Count, tookNextFree = bumped, moves = moved,
                     movesTruncated = plan.Count > 200 ? (bool?)true : null };
    }

    // ---------------------------------------------------------------- point groups

    /// <summary>
    /// Point group settings: name, description, UDP classification, the elevation / raw description overrides and
    /// the style overrides (an empty style name turns that override off).
    /// </summary>
    private static object PointGroupSet(EditContext c, JsonElement p)
    {
        const string op = "point_group_set";
        var g = NeedGroup(c, NeedStr(p, "group"), op, OpenMode.ForWrite);
        bool all = g.Name == CivilDb.PointGroup.AllPointsGroupName;
        var changed = new List<string>();
        if (StrParam(p, "new_name") is { Length: > 0 } nn)
        {
            if (all) throw new ArgumentException($"{op}: '{g.Name}' cannot be renamed.");
            if (TryGroup(c, nn) is { } other && other.ObjectId != g.ObjectId) throw new ArgumentException($"{op}: a point group '{nn}' exists.");
            g.Name = nn; changed.Add("name");
        }
        if (StrParam(p, "description") is string d) { g.Description = d; changed.Add("description"); }
        if (StrParam(p, "udp_classification") is { Length: > 0 } cls)
        {
            if (SameName(cls, "all")) g.UseAllClassifications();
            else if (SameName(cls, "none")) g.UseNoneClassification();
            else
            {
                try { g.UseCustomClassification(cls); }
                catch (Exception ex) { throw new ArgumentException($"{op}: UDP classification '{cls}' not found (list_user_properties): {ex.Message}"); }
            }
            changed.Add("udpClassification");
        }
        if (p.TryGetProperty("elevation_override", out var eo))
        {
            if (eo.ValueKind is JsonValueKind.False or JsonValueKind.Null) g.IsElevationOverridden = false;
            else
            {
                var info = g.ElevationOverride;
                info.ActiveOverrideType = CivilDb.PointGroupOverrideType.FixedValue;
                info.FixedElevation = Number(eo, $"{op} elevation_override");
                g.IsElevationOverridden = true;
            }
            changed.Add("elevationOverride");
        }
        if (p.TryGetProperty("raw_description_override", out var ro))
        {
            if (ro.ValueKind is JsonValueKind.False or JsonValueKind.Null) g.IsRawDescriptionOverridden = false;
            else
            {
                var info = g.RawDescriptionOverride;
                info.ActiveOverrideType = CivilDb.PointGroupOverrideType.FixedValue;
                info.FixedRawDescription = Text(ro);
                g.IsRawDescriptionOverridden = true;
            }
            changed.Add("rawDescriptionOverride");
        }
        if (StrParam(p, "point_style") is string ps)
        {
            if (ps.Length == 0) g.IsPointStyleOverridden = false;
            else { g.PointStyleId = Styles.Id(c.Civ.Styles.PointStyles, ps, "point style"); g.IsPointStyleOverridden = true; }
            changed.Add("pointStyle");
        }
        if (StrParam(p, "label_style") is string ls)
        {
            if (ls.Length == 0) g.IsPointLabelStyleOverridden = false;
            else
            {
                g.PointLabelStyleId = Styles.Id(c.Civ.Styles.LabelStyles.PointLabelStyles.LabelStyles, ls, "point label style");
                g.IsPointLabelStyleOverridden = true;
            }
            changed.Add("labelStyle");
        }
        if (changed.Count == 0)
            throw new ArgumentException($"{op}: give new_name, description, udp_classification, elevation_override, raw_description_override, point_style or label_style.");
        g.Update();
        return new
        {
            group = g.Name, changed, points = (long)g.PointsCount,
            udpClassification = Safe(() => g.UDPClassificationApplyType == CivilDb.UDPClassificationApplyType.Custom ? g.UDPClassificationName : g.UDPClassificationApplyType.ToString()),
            elevationOverride = g.IsElevationOverridden ? Safe(() => R3(g.ElevationOverride.FixedElevation)) : null,
            rawDescriptionOverride = g.IsRawDescriptionOverridden ? Safe(() => g.RawDescriptionOverride.FixedRawDescription) : null,
            pointStyle = g.IsPointStyleOverridden ? Styles.NameOf(c.Tr, g.PointStyleId) : null,
            labelStyle = g.IsPointLabelStyleOverridden ? Styles.NameOf(c.Tr, g.PointLabelStyleId) : null,
        };
    }

    // ---------------------------------------------------------------- description keys

    private static object DescriptionKeyDelete(EditContext c, JsonElement p)
    {
        const string op = "description_key_delete";
        var sets = CivilDb.PointDescriptionKeySetCollection.GetPointDescriptionKeySets(c.Db);
        string setName = StrParam(p, "key_set") ?? "Default";
        if (!sets.Contains(setName)) throw new ArgumentException($"{op}: no description key set '{setName}' (list_description_keys).");
        var set = (CivilDb.PointDescriptionKeySet)c.Tr.GetObject(sets[setName], OpenMode.ForWrite);
        var codes = Has(p, "codes") ? StrList(p, "codes", 1000) : new List<string> { NeedStr(p, "code") };
        var missing = codes.Where(code => !set.Contains(code)).ToList();
        if (missing.Count > 0) throw new ArgumentException($"{op}: code(s) {string.Join(", ", missing)} not in '{setName}'.");
        foreach (var code in codes) set.Remove(set[code]);
        return new { keySet = setName, removed = codes, remaining = set.Count };
    }

    /// <summary>The order Civil 3D searches description key sets in (first match wins). Sets not named keep their order after these.</summary>
    private static object DescriptionKeyOrder(EditContext c, JsonElement p)
    {
        const string op = "description_key_order";
        var sets = CivilDb.PointDescriptionKeySetCollection.GetPointDescriptionKeySets(c.Db);
        var names = StrList(p, "order", 200);
        var order = new ObjectIdCollection();
        var seen = new HashSet<ObjectId>();
        foreach (var n in names)
        {
            if (!sets.Contains(n)) throw new ArgumentException($"{op}: no description key set '{n}' (list_description_keys).");
            var id = sets[n];
            if (seen.Add(id)) order.Add(id);
        }
        foreach (ObjectId id in sets.SearchOrder) if (seen.Add(id)) order.Add(id);
        sets.SearchOrder = order;
        var now = new List<string>();
        foreach (ObjectId id in sets.SearchOrder) now.Add(((CivilDb.PointDescriptionKeySet)c.Tr.GetObject(id, OpenMode.ForRead)).Name);
        return new { searchOrder = now };
    }

    /// <summary>description_key_create's scale and rotation parameters (called from CivilOps).</summary>
    internal static void ApplyKeyParameters(JsonElement p, CivilDb.PointDescriptionKey key)
    {
        if (WholeOrNull(p, "scale_parameter") is int sp) { key.ScaleParameter = sp; key.ApplyScaleParameter = true; }
        if (PositiveParam(p, "fixed_scale") is double fs) { key.FixedScaleFactor = fs; key.ApplyFixedScaleFactor = true; }
        if (BoolParam(p, "apply_drawing_scale") is bool ds) key.ApplyDrawingScale = ds;
        if (BoolParam(p, "scale_xy") is bool sxy) key.ApplyScaleXY = sxy;
        if (BoolParam(p, "scale_z") is bool sz) key.ApplyScaleZ = sz;
        if (WholeOrNull(p, "marker_rotation_parameter") is int mp) { key.MarkerRotationParameter = mp; key.ApplyMarkerRotationParameter = true; }
        if (DblParam(p, "fixed_marker_rotation_deg") is double fm) { key.FixedMarkerRotation = Rad(fm); key.ApplyFixedMarkerRotation = true; }
        if (WholeOrNull(p, "label_rotation_parameter") is int lp) { key.LabelRotationParameter = lp; key.ApplyLabelRotationParameter = true; }
        if (DblParam(p, "fixed_label_rotation_deg") is double fl) { key.FixedLabelRotation = Rad(fl); key.ApplyFixedLabelRotation = true; }
        if (Has(p, "rotation_direction"))
            key.RotationDirection = Choice(p, "rotation_direction", "counterclockwise", "clockwise", "counterclockwise") == "clockwise"
                ? Autodesk.Civil.RotationDirType.Clockwise : Autodesk.Civil.RotationDirType.Counterclockwise;
    }

    private static int? WholeOrNull(JsonElement p, string name) => Has(p, name) ? WholeParam(p, name, 0, 0, 100) : null;
}
