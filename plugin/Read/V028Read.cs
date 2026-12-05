namespace C3dMcpBridge;

/// <summary>
/// Reads added in 0.28: profile view overrides and hatch areas, label group members, surface operation history,
/// corridor transitions / regions / codes, and pay items on objects. Facts only.
/// </summary>
internal static class V028Read
{
    // ---------------------------------------------------------------- profile view overrides and hatch areas

    private static object Row(CivilDb.GraphOverride o, string? name, ObjectId id, Transaction tr) => new
    {
        name, handle = id.IsNull ? null : H(id), draw = Safe(() => o.Draw),
        overrideStyle = Safe(() => o.UseOverrideStyle) is true ? Safe(() => o.OverrideStyleName) : null,
    };

    public static object GetProfileViewOverrides(JsonElement p) => WithRead((db, tr) =>
    {
        var pv = FindProfileView(Civ, tr, NeedStr(p, "profile_view"));
        List<object> Collect<T>(Func<IEnumerable<T>> items, Func<T, string> name, Func<T, ObjectId> id) where T : CivilDb.GraphOverride
        {
            var rows = new List<object>();
            try
            {
                foreach (var o in items())
                {
                    string? n = null; ObjectId oid = ObjectId.Null;
                    try { n = name(o); } catch { }
                    try { oid = id(o); } catch { }
                    rows.Add(Row(o, n, oid, tr));
                }
            }
            catch { }
            return rows;
        }
        var hatch = new List<object>();
        try
        {
            foreach (CivilDb.ProfileHatchArea a in pv.HatchAreas)
            {
                var crit = new List<object>();
                try
                {
                    foreach (CivilDb.ProfileCriteria cr in a.Criteria)
                        crit.Add(new { profile = Safe(() => cr.ProfileName), boundary = Safe(() => cr.BoundaryType.ToString()) });
                }
                catch { }
                hatch.Add(new { name = a.Name, shapeStyle = Safe(() => a.ShapeStyleName), criteria = crit });
            }
        }
        catch { }
        return new
        {
            profileView = pv.Name,
            profiles = Collect(() => pv.GraphOverrides, o => o.ProfileName, o => o.ProfileId),
            pipes = Collect(() => pv.PipeOverrides, o => o.PipeName, o => o.PipeId),
            structures = Collect(() => pv.StructureOverrides, o => o.StructName, o => o.StructId),
#if C3D2024
            pressurePipes = (List<object>?)null, fittings = (List<object>?)null, appurtenances = (List<object>?)null,
#else
            pressurePipes = Collect(() => CivilDb.ProfileViewPressurePipesExtension.GetPressurePipeOverrides(pv), o => o.PressurePartName, o => o.PressurePartId),
            fittings = Collect(() => CivilDb.ProfileViewPressurePipesExtension.GetPressureFittingOverrides(pv), o => o.PressurePartName, o => o.PressurePartId),
            appurtenances = Collect(() => CivilDb.ProfileViewPressurePipesExtension.GetPressureAppurtenanceOverrides(pv), o => o.PressurePartName, o => o.PressurePartId),
#endif
            hatchAreas = hatch,
            note = "draw false = hidden in this view only; overrideStyle = this view's style for the part (null: its own style). " +
                   "Network parts hidden with profile_view_overrides_set are no longer listed (Civil 3D drops them from the list).",
        };
    });

    // ---------------------------------------------------------------- label group members

    public static object GetLabelGroup(JsonElement p) => WithRead((db, tr) =>
    {
        string h = NeedStr(p, "handle");
        var obj = tr.GetObject(IdFromHandle(db, h), OpenMode.ForRead);
        if (obj is not CivilDb.LabelGroup g)
            throw new ArgumentException($"get_label_group: {h} ({obj.GetType().Name}) is not a label group.");
        int limit = IntParam(p, "limit", 200, 1, 5000);
        int n = (int)g.SubEntityCount;
        var members = new List<object>();
        for (int i = 0; i < Math.Min(n, limit); i++)
        {
            var m = g.GetAt((uint)i);
            var comps = new List<string>();
            try
            {
                foreach (ObjectId cid in m.GetTextComponentIds())
                    if (Styles.ComponentName(tr.GetObject(cid, OpenMode.ForRead)) is string cn) comps.Add(cn);
            }
            catch { }
            members.Add(new
            {
                index = i, location = Safe(() => new[] { R3(m.LabelLocation.X), R3(m.LabelLocation.Y) }), visible = Safe(() => m.Visibility),
                dragged = Safe(() => m.Dragged), pinned = Safe(() => m.Pinned), flipped = Safe(() => m.Flipped),
                rotationDeg = Safe(() => R3(m.RotationAngle * 180 / Math.PI)),
                allows = new { dragging = Safe(() => m.AllowsDragging), flipping = Safe(() => m.AllowsFlipping), pinning = Safe(() => m.AllowsPinning),
                               rotating = Safe(() => m.CanRotate) },
                components = comps,
            });
        }
        return new
        {
            handle = h, type = g.GetType().Name, style = Safe(() => g.StyleName), labels = n, returned = members.Count,
            truncated = n > members.Count, members,
        };
    });

    // ---------------------------------------------------------------- surface operation history

    public static object GetSurfaceOperations(JsonElement p) => WithRead((db, tr) =>
    {
        var surf = FindSurface(Civ, tr, NeedStr(p, "surface"));
        var ops = surf.Operations;
        var rows = new List<object>();
        for (int i = 0; i < ops.Count; i++)
        {
            var o = ops[i];
            rows.Add(new { index = i, kind = SheetNetworkOps.OperationKind(o), enabled = Safe(() => o.Enabled) });
        }
        return new
        {
            surface = surf.Name, type = surf.GetType().Name, operations = rows,
            note = "In build order (index 0 first). surface_operations_set enables, disables, moves or removes them by index.",
        };
    });

    // ---------------------------------------------------------------- corridors

    private static object Value(object? v) => v switch { double d => R3(d), null => null!, _ => v };

    public static object GetCorridorTransitions(JsonElement p) => WithRead((db, tr) =>
    {
        var cor = FindCorridor(Civ, tr, NeedStr(p, "corridor"));
        string? only = StrParam(p, "baseline");
        var baselines = new List<object>();
        foreach (CivilDb.Baseline b in cor.Baselines)
        {
            if (only != null && !SameName(b.Name, only)) continue;
            var sets = new List<object>();
            try
            {
                foreach (var s in b.getTransitions())
                {
                    var rows = new List<object>();
                    for (int i = 0; i < s.TransitionCount; i++)
                    {
                        var t = s.GetTransitionAt(i);
                        rows.Add(new
                        {
                            parameter = Safe(() => t.ParameterName), type = Safe(() => t.TransitionType.ToString()),
                            side = Safe(() => t.HasSide ? t.Side.ToString() : null),
                            startStation = Safe(() => t.HasStartStation ? R3(t.StartStation) : (double?)null),
                            endStation = Safe(() => t.HasEndStation ? R3(t.EndStation) : (double?)null),
                            startValue = Safe(() => Value(t.StartValue)), endValue = Safe(() => Value(t.EndValue)),
                        });
                    }
                    sets.Add(new
                    {
                        name = Safe(() => s.Name), subassembly = Safe(() => s.SubassemblyName), nameType = Safe(() => s.NameType.ToString()),
                        comment = Safe(() => s.Comment), stationLocked = Safe(() => s.StationLocked), transitions = rows,
                    });
                }
            }
            catch (Exception ex) { sets.Add(new { error = ex.Message }); }
            baselines.Add(new { name = b.Name, transitionSets = sets });
        }
        return new { corridor = cor.Name, baselines };
    });

    public static object GetCorridorRegions(JsonElement p) => WithRead((db, tr) =>
    {
        var cor = FindCorridor(Civ, tr, NeedStr(p, "corridor"));
        string? only = StrParam(p, "baseline");
        var baselines = new List<object>();
        foreach (CivilDb.Baseline b in cor.Baselines)
        {
            if (only != null && !SameName(b.Name, only)) continue;
            var regions = new List<object>();
            foreach (CivilDb.BaselineRegion rg in b.BaselineRegions)
            {
                regions.Add(new
                {
                    name = rg.Name, startStation = R3(rg.StartStation), endStation = R3(rg.EndStation),
                    assembly = NameOf(tr, () => rg.AssemblyId),
                    additionalStations = Safe(() => rg.AdditionalStations().Select(R3).ToList()),
                    overriddenStations = Safe(() => rg.GetOverriddenStations().Select(o => new
                    {
                        station = R3(o.Station), geometry = o.IsGeometryOverridden, parameters = o.IsParameterOverridden,
                    }).ToList()),
                    frequencyStations = Safe(() => rg.SortedStations().Length),
                });
            }
            baselines.Add(new
            {
                name = b.Name, alignment = NameOf(tr, () => b.AlignmentId), featureLineBased = Safe(() => b.IsFeatureLineBased()), regions,
            });
        }
        return new { corridor = cor.Name, baselines };
    });

    public static object GetCorridorCodes(JsonElement p) => WithRead((db, tr) =>
    {
        var cor = FindCorridor(Civ, tr, NeedStr(p, "corridor"));
        var fl = new List<object>();
        try
        {
            foreach (CivilDb.FeatureLineCodeInfo f in cor.FeatureLineCodeInfos)
                fl.Add(new { code = Safe(() => f.CodeName), connected = Safe(() => f.IsConnected), payItems = Safe(() => f.PayItems) });
        }
        catch { }
        return new
        {
            corridor = cor.Name, codeSetStyle = Safe(() => cor.CodeSetStyleName),
            pointCodes = Safe(() => cor.GetPointCodes()), linkCodes = Safe(() => cor.GetLinkCodes()), shapeCodes = Safe(() => cor.GetShapeCodes()),
            featureLineCodes = fl,
        };
    });

    // ---------------------------------------------------------------- pay items

    public static object GetPayItems(JsonElement p) => WithRead((db, tr) =>
    {
        var rows = new List<object>();
        foreach (var h in StrList(p, "handles", 2000))
        {
            var id = IdFromHandle(db, h);
            var ids = new List<string>();
            try { foreach (string s in CivilDb.QTOUtility.GetPayItemIds(id)) ids.Add(s); }
            catch (Exception ex) { rows.Add(new { handle = h, error = ex.Message }); continue; }
            rows.Add(new { handle = h, type = tr.GetObject(id, OpenMode.ForRead).GetType().Name, payItems = ids });
        }
        return new
        {
            objects = rows, payItemFile = Safe(() => CivilDb.QTOUtility.PayItemFilePath),
            payItemFileFormat = Safe(() => CivilDb.QTOUtility.PayItemFileFormat.ToString()),
        };
    });
}
