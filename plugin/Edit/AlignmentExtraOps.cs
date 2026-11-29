namespace C3dMcpBridge;

/// <summary>
/// Alignment extras (roadmap #77): reverse, copy to a site, polyline from the alignment; reads of stations at intervals /
/// geometry points and of the distance to another alignment. Starting chainage, profile update mode and split profile
/// views are property_set settings.
/// </summary>
internal static class AlignmentExtraOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["alignment_reverse"] = Reverse;
        ops["alignment_copy_to_site"] = CopyToSite;
        ops["alignment_to_polyline"] = ToPolyline;
    }

    private static object Reverse(EditContext c, JsonElement p)
    {
        var a = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"), OpenMode.ForWrite);
        var start = a.StartPoint; var end = a.EndPoint;
        if (a.GetProfileIds().Count > 0 && !(BoolParam(p, "confirm") ?? false))
            throw new ArgumentException($"alignment_reverse: '{a.Name}' has {a.GetProfileIds().Count} profile(s); reversing changes their stationing. Add confirm: true.");
        a.Reverse();
        return new { alignment = a.Name, startBefore = P3(start), endBefore = P3(end), start = P3(a.StartPoint), end = P3(a.EndPoint),
                     length = R3(a.Length) };
    }

    private static object CopyToSite(EditContext c, JsonElement p)
    {
        var a = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"), OpenMode.ForWrite);
        string site = NeedStr(p, "site");
        var before = c.Civ.GetAlignmentIds().Count + c.Civ.GetSitelessAlignmentIds().Count;
        if (TryFindSite(c.Civ, c.Tr, site) is { } s) a.CopyToSite(s.ObjectId);
        else throw new ArgumentException($"alignment_copy_to_site: no site '{site}' (site_create).");
        return new { alignment = a.Name, site, alignmentsBefore = before };
    }

    private static object ToPolyline(EditContext c, JsonElement p)
    {
        var a = FindAlignment(c.Civ, c.Tr, NeedStr(p, "alignment"));
        var id = a.GetPolyline();
        if (id.IsNull) throw new InvalidOperationException("alignment_to_polyline: Civil 3D made no polyline.");
        var pl = (Entity)c.Tr.GetObject(id, OpenMode.ForWrite);
        if (StrParam(p, "layer") is { Length: > 0 }) pl.LayerId = c.Layer(p);
        return new { alignment = a.Name, handle = H(id), type = DxfOrName(id), layer = pl.Layer, length = Safe(() => R3(((Curve)pl).GetDistanceAtParameter(((Curve)pl).EndParam))) };
    }

    // ---------------------------------------------------------------- reads

    public static object AlignmentStations(JsonElement p) => WithRead<object>((db, tr) =>
    {
        var a = FindAlignment(Civ, tr, NeedStr(p, "alignment"));
        string kind = Choice(p, "kind", "geometry", "geometry", "interval", "pi", "equation", "all");
        int limit = IntParam(p, "limit", 1000, 1, 20000);
        CivilDb.Station[] set = kind switch
        {
            "interval" => a.GetStationSet(CivilDb.StationTypes.Major, PositiveParam(p, "interval") ?? throw new ArgumentException("alignment_stations: interval is required for kind interval.")),
            "pi" => a.GetStationSet(CivilDb.StationTypes.PIPoint),
            "equation" => a.GetStationSet(CivilDb.StationTypes.Equation),
            "all" => a.GetStationSet(CivilDb.StationTypes.All, PositiveParam(p, "interval") ?? 20, (PositiveParam(p, "interval") ?? 20) / 2),
            _ => a.GetStationSet(CivilDb.StationTypes.GeometryPoint),
        };
        var rows = set.Take(limit).Select(st => new
        {
            station = R3(st.RawStation), label = Safe(() => a.GetStationStringWithEquations(st.RawStation)),
            at = new[] { R3(st.Location.X), R3(st.Location.Y) }, type = st.StationType.ToString(),
            geometry = kind == "geometry" ? Safe(() => st.GeometryStationType.ToString()) : null,
        }).ToList();
        return new { alignment = a.Name, kind, total = set.Length, returned = rows.Count, truncated = set.Length > rows.Count, stations = rows };
    });

    public static object AlignmentDistance(JsonElement p) => WithRead<object>((db, tr) =>
    {
        var a = FindAlignment(Civ, tr, NeedStr(p, "alignment"));
        var other = FindAlignment(Civ, tr, NeedStr(p, "other"));
        var stations = NumList(p, "stations", 2000);
        if (stations.Count == 0) throw new ArgumentException("alignment_distance: give stations [..].");
        var rows = new List<object>();
        foreach (double st in stations)
        {
            double d = 0, so = 0;
            try { a.DistanceToAlignment(st, other, ref d, ref so); rows.Add(new { station = R3(st), distance = R3(d), otherStation = R3(so) }); }
            catch (Exception ex) { rows.Add(new { station = R3(st), distance = (double?)null, otherStation = (double?)null, error = ex.Message }); }
        }
        return new { alignment = a.Name, other = other.Name, rows };
    });

    /// <summary>Profile view coordinates both ways: drawing points -> station / elevation (FindStationAndElevationAtXY),
    /// station / elevation pairs -> drawing points (FindXYAtStationAndElevation).</summary>
    public static object ProfileViewPoint(JsonElement p) => WithRead<object>((db, tr) =>
    {
        var pv = FindProfileView(Civ, tr, NeedStr(p, "profile_view"));
        var points = Has(p, "points") ? PtList(p, "points", "profile_view_point points", 1, 5000) : new List<Point3d>();
        var pairs = ArrParam(p, "stations", 5000);
        if (points.Count == 0 && pairs.Count == 0)
            throw new ArgumentException("profile_view_point: give points [[x, y], ...] and / or stations [[station, elevation], ...].");
        var fromXy = points.Select(q =>
        {
            double st = 0, el = 0;
            bool ok;
            try { ok = pv.FindStationAndElevationAtXY(q.X, q.Y, ref st, ref el); } catch { ok = false; }
            return (object)new { at = new[] { R3(q.X), R3(q.Y) }, inside = ok, station = ok ? R3(st) : (double?)null, elevation = ok ? R3(el) : (double?)null };
        }).ToList();
        var toXy = pairs.Select((e, i) =>
        {
            if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() != 2)
                throw new ArgumentException($"profile_view_point: stations item {i + 1} must be [station, elevation].");
            double st = Number(e[0], "station"), el = Number(e[1], "elevation"), x = 0, y = 0;
            bool ok;
            try { ok = pv.FindXYAtStationAndElevation(st, el, ref x, ref y); } catch { ok = false; }
            return (object)new { station = R3(st), elevation = R3(el), inside = ok, at = ok ? new[] { R3(x), R3(y) } : null };
        }).ToList();
        return new
        {
            profileView = pv.Name, stationRange = new[] { R3(pv.StationStart), R3(pv.StationEnd) },
            elevationRange = new[] { R3(pv.ElevationMin), R3(pv.ElevationMax) },
            fromPoints = fromXy, fromStations = toXy,
            note = "inside: false when the point or the station / elevation is outside the view's graph.",
        };
    });

    private static readonly (string Name, Autodesk.Civil.SuperelevationCrossSegmentType Type)[] CrossSegments =
    {
        ("left_outside_shoulder", Autodesk.Civil.SuperelevationCrossSegmentType.LeftOutShoulderCrossSlope),
        ("left_outside_lane", Autodesk.Civil.SuperelevationCrossSegmentType.LeftOutLaneCrossSlope),
        ("left_inside_lane", Autodesk.Civil.SuperelevationCrossSegmentType.LeftInLaneCrossSlope),
        ("left_inside_shoulder", Autodesk.Civil.SuperelevationCrossSegmentType.LeftInShoulderCrossSlope),
        ("right_inside_shoulder", Autodesk.Civil.SuperelevationCrossSegmentType.RightInShoulderCrossSlope),
        ("right_inside_lane", Autodesk.Civil.SuperelevationCrossSegmentType.RightInLaneCrossSlope),
        ("right_outside_lane", Autodesk.Civil.SuperelevationCrossSegmentType.RightOutLaneCrossSlope),
        ("right_outside_shoulder", Autodesk.Civil.SuperelevationCrossSegmentType.RightOutShoulderCrossSlope),
    };

    /// <summary>Cross slopes of an alignment's superelevation at stations (Alignment.GetCrossSlopeAtStation), per
    /// lane / shoulder segment. Facts only: the slopes Civil 3D computes from the superelevation data.</summary>
    public static object AlignmentCrossSlope(JsonElement p) => WithRead<object>((db, tr) =>
    {
        var a = FindAlignment(Civ, tr, NeedStr(p, "alignment"));
        var stations = NumList(p, "stations", 2000);
        if (stations.Count == 0) throw new ArgumentException("alignment_cross_slope: give stations [..].");
        bool smoothing = BoolParam(p, "smoothing") ?? true;
        var wanted = Has(p, "segments") ? ArrParam(p, "segments", 8).Select(e => e.GetString() ?? "").ToList() : null;
        var segs = CrossSegments.Where(x => wanted == null || wanted.Contains(x.Name)).ToList();
        if (wanted != null && segs.Count != wanted.Count)
            throw new ArgumentException("alignment_cross_slope: segments are " + string.Join(", ", CrossSegments.Select(x => x.Name)) + ".");
        var rows = stations.Select(st =>
        {
            var slopes = new Dictionary<string, object?>();
            foreach (var (name, type) in segs)
            {
                try { slopes[name] = Math.Round(a.GetCrossSlopeAtStation(st, type, smoothing), 6); }
                catch (Exception ex) { slopes[name] = null; slopes[name + "Error"] = ex.Message; }
            }
            return new { station = R3(st), slopes };
        }).ToList();
        return new { alignment = a.Name, smoothing, units = "ratio (m/m), with the sign Civil 3D reports", rows };
    });
}
