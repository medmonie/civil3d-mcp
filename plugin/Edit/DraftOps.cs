using Autodesk.AutoCAD.DatabaseServices.Filters;

namespace C3dMcpBridge;

/// <summary>
/// Drafting extras (v0.27): construction lines and rays, multilines (MLINE, e.g. both kerbs of a road), 2D solids, and
/// clipping an xref or block reference to a boundary (XCLIP).
/// </summary>
internal static class DraftOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["draw_xline"] = DrawXline;
        ops["draw_mline"] = DrawMline;
        ops["draw_solid"] = DrawSolid;
        ops["xref_clip"] = XrefClip;
    }

    private static object DrawXline(EditContext c, JsonElement p)
    {
        var basePt = NeedPt(p, "through", "draw_xline");
        Vector3d dir;
        if (OptPt(p, "to", "draw_xline") is Point3d to)
        {
            dir = to - basePt;
            if (dir.Length < 1e-9) throw new ArgumentException("draw_xline: 'to' is the same point as 'through'.");
        }
        else if (DblParam(p, "angle_deg") is double a) dir = new Vector3d(Math.Cos(Rad(a)), Math.Sin(Rad(a)), 0);
        else throw new ArgumentException("draw_xline: give 'to' (a second point) or angle_deg.");
        bool ray = BoolParam(p, "ray") ?? false;
        Curve e = ray ? new Ray { BasePoint = basePt, UnitDir = dir.GetNormal() } : new Xline { BasePoint = basePt, UnitDir = dir.GetNormal() };
        var id = c.Append(e, p);
        return new { handle = H(id), type = ray ? "RAY" : "XLINE", angleDeg = Deg(Math.Atan2(dir.Y, dir.X)) };
    }

    private static object DrawMline(EditContext c, JsonElement p)
    {
        var pts = PtList(p, "points", "draw_mline", 2, 5000);
        var ml = new Mline();
        ml.SetDatabaseDefaults(c.Db);
        if (StrParam(p, "style") is string sn)
        {
            var dict = (DBDictionary)c.Tr.GetObject(c.Db.MLStyleDictionaryId, OpenMode.ForRead);
            var key = Entries(dict).Select(e => e.Key).FirstOrDefault(k => SameName(k, sn))
                      ?? throw new ArgumentException($"draw_mline: multiline style '{sn}' not found. Styles here: {string.Join(", ", Entries(dict).Select(e => e.Key))}.");
            ml.Style = dict.GetAt(key);
        }
        else ml.Style = c.Db.CmlstyleID;
        ml.Normal = Vector3d.ZAxis;
        ml.Justification = Choice(p, "justification", "zero", "top", "zero", "bottom") switch
        {
            "top" => MlineJustification.Top, "bottom" => MlineJustification.Bottom, _ => MlineJustification.Zero,
        };
        if (PositiveParam(p, "scale") is double sc) ml.Scale = sc;
        foreach (var q in pts) ml.AppendSegment(q);
        if (BoolParam(p, "closed") ?? false) ml.IsClosed = true;
        var id = c.Append(ml, p);
        return new { handle = H(id), vertices = pts.Count, scale = R3(ml.Scale),
                     note = "The style's element offsets are multiplied by scale (e.g. a style with elements at +-0.5 and scale 7.3 draws lines 7.3 apart)." };
    }

    private static object DrawSolid(EditContext c, JsonElement p)
    {
        var pts = PtList(p, "points", "draw_solid", 3, 4);
        // AutoCAD's SOLID takes the 3rd and 4th corners crosswise; points are given here in order around the shape.
        var e = pts.Count == 3 ? new Solid(pts[0], pts[1], pts[2]) : new Solid(pts[0], pts[1], pts[3], pts[2]);
        var id = c.Append(e, p);
        return new { handle = H(id), corners = pts.Count };
    }

    /// <summary>ObjectARX's ACDB_INFINITE_XCLIP_DEPTH: no front / back clipping plane (the default of XCLIP).</summary>
    private const double InfiniteDepth = 1.0e300;

    /// <summary>Clip a block reference or xref to a polygon (or remove the clip): its extension dictionary ACAD_FILTER / SPATIAL.</summary>
    private static object XrefClip(EditContext c, JsonElement p)
    {
        string h = NeedStr(p, "handle");
        var br = c.Tr.GetObject(IdFromHandle(c.Db, h), OpenMode.ForWrite) as BlockReference
                 ?? throw new ArgumentException($"xref_clip: {h} is not an xref or block reference.");
        bool remove = BoolParam(p, "remove") ?? false;
        // AutoCAD keeps an inverted clip in an extra round-trip record with its own boundary rules; the API's
        // SpatialFilter.Inverted does not write it (live test 0.27: it always read back false). Refuse instead of
        // drawing a normal clip the caller did not ask for.
        if (BoolParam(p, "inverted") == true)
            throw new ArgumentException("xref_clip: an inverted clip cannot be made through the API. Clip here without 'inverted', " +
                                        "then use XCLIP > Invert clip in Civil 3D.");

        DBDictionary? FilterDict(bool create)
        {
            if (br.ExtensionDictionary.IsNull)
            {
                if (!create) return null;
                br.CreateExtensionDictionary();
            }
            var ext = (DBDictionary)c.Tr.GetObject(br.ExtensionDictionary, OpenMode.ForWrite);
            if (ext.Contains("ACAD_FILTER")) return (DBDictionary)c.Tr.GetObject(ext.GetAt("ACAD_FILTER"), OpenMode.ForWrite);
            if (!create) return null;
            var fd = new DBDictionary();
            ext.SetAt("ACAD_FILTER", fd);
            c.Tr.AddNewlyCreatedDBObject(fd, true);
            return fd;
        }

        if (remove)
        {
            var fd = FilterDict(false);
            if (fd == null || !fd.Contains("SPATIAL")) return new { handle = h, removed = false, note = "it had no clip boundary" };
            var old = c.Tr.GetObject(fd.GetAt("SPATIAL"), OpenMode.ForWrite);
            fd.Remove("SPATIAL");
            old.Erase();
            return new { handle = h, removed = true };
        }

        List<Point3d> pts;
        if (Has(p, "rectangle"))
        {
            var r = NumList(p, "rectangle", 4);
            if (r.Count != 4 || r[2] <= r[0] || r[3] <= r[1]) throw new ArgumentException("xref_clip: rectangle is [xmin, ymin, xmax, ymax].");
            pts = new List<Point3d> { new(r[0], r[1], 0), new(r[2], r[1], 0), new(r[2], r[3], 0), new(r[0], r[3], 0) };
        }
        else pts = PtList(p, "points", "xref_clip", 3, 1000);
        // The boundary is stored in the block's own coordinates.
        var toBlock = br.BlockTransform.Inverse();
        var local = new Point2dCollection(pts.Select(q => q.TransformBy(toBlock)).Select(q => new Point2d(q.X, q.Y)).ToArray());
        var def = new SpatialFilterDefinition(local, Vector3d.ZAxis, 0.0, InfiniteDepth, InfiniteDepth, true);
        var filterDict = FilterDict(true)!;
        if (filterDict.Contains("SPATIAL"))
        {
            var old = c.Tr.GetObject(filterDict.GetAt("SPATIAL"), OpenMode.ForWrite);
            filterDict.Remove("SPATIAL");
            old.Erase();
        }
        var sf = new SpatialFilter { Definition = def };
        filterDict.SetAt("SPATIAL", sf);
        c.Tr.AddNewlyCreatedDBObject(sf, true);
        return new { handle = h, clipped = true, vertices = pts.Count, inverted = sf.Inverted,
                     note = "Turn the clip frame on or off with XCLIPFRAME (0 hidden, 1 shown and plotted, 2 shown not plotted)." };
    }
}
