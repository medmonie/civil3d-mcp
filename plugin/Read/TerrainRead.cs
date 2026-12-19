namespace C3dMcpBridge;

/// <summary>Surfaces, COGO points, feature lines and parcels (read only).</summary>
internal static class TerrainRead
{
    public static object ListSurfaces(JsonElement p) => WithRead((db, tr) =>
    {
        var rows = new List<object>();
        foreach (ObjectId id in Civ.GetSurfaceIds())
        {
            var s = (CivilDb.Surface)tr.GetObject(id, OpenMode.ForRead);
            // One call for all three elevations: computing the general properties walks the whole surface.
            CivilDb.GeneralSurfaceProperties? g = null;
            string? problem = null;
            try { g = s.GetGeneralProperties(); } catch (Exception ex) { problem = ex.Message; }
            rows.Add(new
            {
                name = s.Name,
                handle = H(id),
                type = s.GetType().Name,
                style = Safe(() => s.StyleName),
                layer = s.Layer,
                description = s.Description,
                outOfDate = Safe(() => s.IsOutOfDate),
                minElevation = g == null ? (double?)null : R3(g.MinimumElevation),
                maxElevation = g == null ? (double?)null : R3(g.MaximumElevation),
                meanElevation = g == null ? (double?)null : R3(g.MeanElevation),
                elevationsUnavailable = problem,
            });
        }
        return new { count = rows.Count, surfaces = rows };
    });

    public static object GetSurfaceElevation(JsonElement p)
    {
        string name = NeedStr(p, "surface_name");
        double x = NeedDbl(p, "x"), y = NeedDbl(p, "y");
        return WithRead((db, tr) =>
        {
            var s = FindSurface(Civ, tr, name);
            if (s is not CivilDb.TinSurface tin)
                throw new ArgumentException($"Surface '{s.Name}' is a {s.GetType().Name}; only TIN surfaces are supported.");
            double? elevation = null;
            string? note = null;
            try { elevation = R3(tin.FindElevationAtXY(x, y)); }
            catch (Exception ex) { note = "No elevation at this point (outside the surface or in a hole): " + ex.Message; }
            return new { surface = s.Name, x, y, elevation, note };
        });
    }

    public static object GetSurfaceVolume(JsonElement p)
    {
        string name = NeedStr(p, "surface_name");
        return WithRead<object>((db, tr) =>
        {
            if (Has(p, "polygon"))
            {
                // Surface.GetBoundedVolumes: cut / fill / net inside a closed polygon - of a volume surface, or of any
                // surface against a datum elevation.
                var surf = FindSurface(Civ, tr, name);
                var poly = PtList(p, "polygon", "get_surface_volume polygon", 3, 5000);
                var border = new Point3dCollection(poly.Select(q => new Point3d(q.X, q.Y, 0)).Append(new Point3d(poly[0].X, poly[0].Y, 0)).ToArray());
                double? datum = DblParam(p, "datum");
                if (datum == null && surf is not CivilDb.TinVolumeSurface && surf is not CivilDb.GridVolumeSurface)
                    throw new ArgumentException($"get_surface_volume: '{surf.Name}' is not a volume surface; give datum (elevation) to measure it against.");
                var b = datum is double dz ? surf.GetBoundedVolumes(border, dz) : surf.GetBoundedVolumes(border);
                return (object)new { surface = surf.Name, polygonVertices = poly.Count, datum, cut = R3(b.Cut), fill = R3(b.Fill), net = R3(b.Net),
                                     note = "Unadjusted volumes (no cut / fill factors) inside the polygon." };
            }
            var s = FindSurface(Civ, tr, name) as CivilDb.TinVolumeSurface
                    ?? throw new ArgumentException($"Surface '{name}' is not a TIN volume surface (create one with surface_volume_create).");
            var v = s.GetVolumeProperties();
            return new
            {
                surface = s.Name,
                baseSurface = NameOf(tr, () => v.BaseSurface),
                comparisonSurface = NameOf(tr, () => v.ComparisonSurface),
                cut = R3(v.UnadjustedCutVolume), fill = R3(v.UnadjustedFillVolume), net = R3(v.UnadjustedNetVolume),
                cutFactor = v.CutFactor, fillFactor = v.FillFactor,
                adjustedCut = R3(v.AdjustedCutVolume), adjustedFill = R3(v.AdjustedFillVolume), adjustedNet = R3(v.AdjustedNetVolume),
            };
        });
    }

    /// <summary>
    /// COGO points, optionally filtered by numbers / ranges, point group, raw description (wildcards * and ?) and a
    /// window; fields: basic (default) or full (styles, layer, lock, full description, grid, latitude / longitude,
    /// primary group, survey flag).
    /// </summary>
    public static object ListCogoPoints(JsonElement p)
    {
        int limit = IntParam(p, "limit", 200, 1, 5000);
        bool full = Choice(p, "fields", "basic", "basic", "full") == "full";
        string? desc = StrParam(p, "description");
        var rx = desc is { Length: > 0 }
            ? new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(desc).Replace("\\*", ".*").Replace("\\?", ".") + "$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            : null;
        double[]? win = null;
        if (Has(p, "window"))
        {
            win = NumList(p, "window", 4).ToArray();
            if (win.Length != 4 || win[0] > win[2] || win[1] > win[3]) throw new ArgumentException("list_cogo_points: window is [xmin, ymin, xmax, ymax].");
        }
        return WithRead((db, tr) =>
        {
            IEnumerable<ObjectId> source = Civ.CogoPoints.Cast<ObjectId>();
            HashSet<uint>? only = null;
            if (Has(p, "numbers")) only = new HashSet<uint>(PointNumbersOf(p));
            if (StrParam(p, "point_group") is { Length: > 0 } g)
            {
                CivilDb.PointGroup? pg = null;
                foreach (ObjectId id in Civ.PointGroups)
                    if (tr.GetObject(id, OpenMode.ForRead) is CivilDb.PointGroup x && SameName(x.Name, g)) pg = x;
                if (pg == null) throw new ArgumentException($"list_cogo_points: no point group '{g}' (list_point_groups).");
                var inGroup = new HashSet<uint>(pg.GetPointNumbers());
                only = only == null ? inGroup : new HashSet<uint>(only.Where(inGroup.Contains));
            }
            if (only != null) source = only.OrderBy(n => n).Where(n => Civ.CogoPoints.Contains(n)).Select(n => Civ.CogoPoints.GetPointByPointNumber(n));
            var chosen = source.Where(id =>
            {
                if (rx == null && win == null) return true;
                var c = (CivilDb.CogoPoint)tr.GetObject(id, OpenMode.ForRead);
                if (rx != null && !rx.IsMatch(c.RawDescription ?? "")) return false;
                if (win != null && (c.Easting < win[0] || c.Easting > win[2] || c.Northing < win[1] || c.Northing > win[3])) return false;
                return true;
            });
            return Paged("points", chosen, limit, id =>
            {
                var c = (CivilDb.CogoPoint)tr.GetObject(id, OpenMode.ForRead);
                if (!full)
                    return new
                    {
                        number = c.PointNumber, name = Safe(() => c.PointName),
                        easting = R3(c.Easting), northing = R3(c.Northing), elevation = R3(c.Elevation),
                        description = Safe(() => c.RawDescription), handle = H(id),
                    };
                return (object)new
                {
                    number = c.PointNumber, name = Safe(() => c.PointName),
                    easting = R3(c.Easting), northing = R3(c.Northing), elevation = R3(c.Elevation),
                    description = Safe(() => c.RawDescription), fullDescription = Safe(() => c.FullDescription), handle = H(id),
                    layer = c.Layer, style = Styles.NameOf(tr, c.StyleId), labelStyle = Styles.NameOf(tr, c.LabelStyleId),
                    styleInEffect = Safe(() => Styles.NameOf(tr, c.StyleIdOverride)), labelStyleInEffect = Safe(() => Styles.NameOf(tr, c.LabelStyleIdOverride)),
                    locked = Safe(() => c.IsLocked), markerRotationDeg = Safe(() => Deg(c.MarkerRotation)), labelRotationDeg = Safe(() => Deg(c.LabelRotation)),
                    labelVisible = Safe(() => c.IsLabelVisible), labelPinned = Safe(() => c.IsLabelPinned),
                    gridEasting = Safe(() => R3(c.GridEasting)), gridNorthing = Safe(() => R3(c.GridNorthing)),
                    latitude = Safe(() => Math.Round(c.Latitude, 8)), longitude = Safe(() => Math.Round(c.Longitude, 8)),
                    primaryGroup = Safe(() => c.PrimaryPointGroupId.IsNull ? null : ((CivilDb.PointGroup)tr.GetObject(c.PrimaryPointGroupId, OpenMode.ForRead)).Name), surveyPoint = Safe(() => c.IsSurveyPoint),
                };
            });
        });
    }

    /// <summary>'numbers': whole numbers or text ranges ("1-100,205").</summary>
    private static IEnumerable<uint> PointNumbersOf(JsonElement p)
    {
        foreach (var e in ArrParam(p, "numbers", 100000))
        {
            if (e.ValueKind == JsonValueKind.Number && e.TryGetUInt32(out var n)) { yield return n; continue; }
            foreach (var part in Text(e).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0))
            {
                var ab = part.Split('-').Select(x => x.Trim()).ToArray();
                if (ab.Length == 2 && uint.TryParse(ab[0], out var a) && uint.TryParse(ab[1], out var b) && b >= a && b - a < 100000)
                { for (uint k = a; k <= b; k++) yield return k; }
                else if (uint.TryParse(part, out var one)) yield return one;
                else throw new ArgumentException($"list_cogo_points: '{part}' is not a point number or a range like 1-100.");
            }
        }
    }

    public static object ListFeatureLines(JsonElement p)
    {
        int limit = IntParam(p, "limit", 200, 1, 5000);
        return WithRead((db, tr) => Paged("featureLines", ModelSpaceIdsByDxf(db, tr, "AECC_FEATURE_LINE"), limit, id =>
        {
            var fl = (CivilDb.FeatureLine)tr.GetObject(id, OpenMode.ForRead);
            return new
            {
                name = Safe(() => fl.Name), handle = H(id), layer = fl.Layer,
                length2d = Safe(() => R3(fl.Length2D)), length3d = Safe(() => R3(fl.Length3D)),
                minElevation = Safe(() => R3(fl.MinElevation)), maxElevation = Safe(() => R3(fl.MaxElevation)),
                points = Safe(() => fl.GetPoints(Autodesk.Civil.FeatureLinePointType.AllPoints).Cast<Point3d>().Take(200).Select(P3).ToList()),
            };
        }));
    }

    public static object ListParcels(JsonElement p)
    {
        int limit = IntParam(p, "limit", 500, 1, 5000);
        return WithRead((db, tr) =>
        {
            var parcels = Civ.GetSiteIds().Cast<ObjectId>()
                .Select(id => (CivilDb.Site)tr.GetObject(id, OpenMode.ForRead))
                .SelectMany(site => site.GetParcelIds().Cast<ObjectId>().Select(id => (site, id)));
            var reply = Paged("parcels", parcels, limit, x =>
            {
                var par = (CivilDb.Parcel)tr.GetObject(x.id, OpenMode.ForRead);
                return new
                {
                    site = x.site.Name, name = Safe(() => par.Name), number = Safe(() => par.Number), handle = H(x.id),
                    centroid = Safe(() => P3(par.Centroid)), address = Safe(() => par.Address), extents = Extents(par),
                };
            });
            reply["note"] = "Read only: the Civil 3D .NET API cannot create parcels.";
            return reply;
        });
    }
}
