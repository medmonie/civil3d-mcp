using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace C3dMcpBridge;

/// <summary>
/// LandXML 1.2 export and import (0.31, roadmap #11).
///
/// Civil 3D's own LandXML export has no API and no command-line form (Export to LandXML is a dialog), so landxml_export
/// writes the file itself from what the API reads: TIN surfaces (points and faces), alignments (lines, curves, spirals)
/// with their profiles, gravity pipe networks (structures with inverts, pipes) and COGO points. The data is read inside
/// the batch and the file is written after the commit, so a dry run writes nothing.
///
/// landxml_import brings in what the plugin can rebuild through the API: TIN surfaces (Civil 3D's CreateFromLandXML),
/// alignments (as tangents through the PIs with free curves and spirals), their layout profiles (PVIs with vertical
/// curves) and COGO points. Pipe networks are not imported (use sewergems_import / watergems_import or Civil 3D's dialog).
/// LandXML coordinates are northing-easting ("N E Z"); the drawing's X is easting.
/// </summary>
internal static class LandXmlOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["landxml_export"] = LandXmlExport;
        ops["landxml_import"] = LandXmlImport;
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const string Ns = "http://www.landxml.org/schema/LandXML-1.2";

    private static string F(double v) => double.IsInfinity(v) || Math.Abs(v) > 1e12 ? "INF" : v.ToString("0.0#####", Inv);
    private static string NE(Point2d q) => $"{F(q.Y)} {F(q.X)}";
    private static string NE(Point3d q) => $"{F(q.Y)} {F(q.X)}";
    private static string NEZ(Point3d q) => $"{F(q.Y)} {F(q.X)} {F(q.Z)}";

    /// <summary>A list parameter of names, or "all"; null when the parameter is absent.</summary>
    private static List<string>? Names(JsonElement p, string name)
    {
        if (!Has(p, name)) return null;
        var v = p.GetProperty(name);
        if (v.ValueKind == JsonValueKind.String && SameName(v.GetString(), "all")) return new List<string>();
        if (v.ValueKind == JsonValueKind.True) return new List<string>();
        return StrList(p, name, 5000);
    }

    private static bool Wanted(List<string> names, string name) => names.Count == 0 || names.Any(n => SameName(n, name));

    // ======================================================================== export

    private static object LandXmlExport(EditContext c, JsonElement p)
    {
        const string op = "landxml_export";
        string path = NeedFullPath(p, "path", op, write: true);
        if (!SameName(Path.GetExtension(path), ".xml")) throw new ArgumentException($"{op}: path must end in .xml.");
        DocumentOps.CheckWritable(p, op, path);
        var surfaces = Names(p, "surfaces");
        var alignments = Names(p, "alignments");
        var networks = Names(p, "pipe_networks");
        string? points = Has(p, "points") ? (p.GetProperty("points").ValueKind == JsonValueKind.True ? "all" : NeedStr(p, "points")) : null;
        if (surfaces == null && alignments == null && networks == null && points == null)
            throw new ArgumentException($"{op}: give surfaces, alignments, pipe_networks and / or points (a list of names, or \"all\").");
        bool profiles = BoolParam(p, "profiles") ?? true;
        string netType = Choice(p, "network_type", "other", "storm", "sanitary", "water", "other");

        string units = "";
        try { units = c.Civ.Settings.DrawingSettings.UnitZoneSettings.DrawingUnits.ToString(); } catch { /* metric */ }
        bool feet = units.IndexOf("feet", StringComparison.OrdinalIgnoreCase) >= 0 || units.IndexOf("foot", StringComparison.OrdinalIgnoreCase) >= 0;

        var root = new XElement(X("LandXML"),
            new XAttribute(XNamespace.Xmlns + "xsi", "http://www.w3.org/2001/XMLSchema-instance"),
            new XAttribute(XNamespace.Get("http://www.w3.org/2001/XMLSchema-instance") + "schemaLocation", Ns + " http://www.landxml.org/schema/LandXML-1.2/LandXML-1.2.xsd"),
            new XAttribute("version", "1.2"), new XAttribute("date", DateTime.Now.ToString("yyyy-MM-dd", Inv)),
            new XAttribute("time", DateTime.Now.ToString("HH:mm:ss", Inv)),
            new XAttribute("language", "English"), new XAttribute("readOnly", "false"));
        root.Add(new XElement(X("Units"), feet
            ? new XElement(X("Imperial"), new XAttribute("areaUnit", "squareFoot"), new XAttribute("linearUnit", "foot"), new XAttribute("volumeUnit", "cubicYard"),
                new XAttribute("temperatureUnit", "fahrenheit"), new XAttribute("pressureUnit", "inchHG"), new XAttribute("diameterUnit", "foot"),
                new XAttribute("angularUnit", "decimal degrees"), new XAttribute("directionUnit", "decimal degrees"))
            : new XElement(X("Metric"), new XAttribute("areaUnit", "squareMeter"), new XAttribute("linearUnit", "meter"), new XAttribute("volumeUnit", "cubicMeter"),
                new XAttribute("temperatureUnit", "celsius"), new XAttribute("pressureUnit", "milliBars"), new XAttribute("diameterUnit", "meter"),
                new XAttribute("angularUnit", "decimal degrees"), new XAttribute("directionUnit", "decimal degrees"))));
        root.Add(new XElement(X("Project"), new XAttribute("name", Path.GetFileNameWithoutExtension(c.Doc.Name))));
        root.Add(new XElement(X("Application"), new XAttribute("name", "Civil 3D MCP"), new XAttribute("manufacturer", "C3dMcpBridge"),
            new XAttribute("version", BridgeInfo.Version)));

        var counts = new Dictionary<string, int>();
        if (points != null) counts["points"] = ExportPoints(c, root, points);
        if (alignments != null)
        {
            counts["alignments"] = ExportAlignments(c, root, alignments, profiles, out int np);
            counts["profiles"] = np;
        }
        if (surfaces != null)
        {
            counts["surfaces"] = ExportSurfaces(c, root, surfaces, out int pts, out int faces);
            counts["surfacePoints"] = pts; counts["surfaceFaces"] = faces;
        }
        if (networks != null)
        {
            counts["pipeNetworks"] = ExportNetworks(c, root, networks, netType, out int nStructs, out int nPipes);
            counts["structures"] = nStructs; counts["pipes"] = nPipes;
        }

        var doc = new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
        c.AfterCommit.Add(() =>
        {
            using (var w = XmlWriter.Create(path, new XmlWriterSettings { Indent = true, Encoding = new System.Text.UTF8Encoding(false) }))
                doc.Save(w);
            Audit.Write(op, new { path, counts });
        });
        return new { queued = true, path, units = feet ? "imperial (foot)" : "metric (meter)", counts, note = "LandXML 1.2, written after the batch is committed." };
    }

    private static XName X(string local) => XName.Get(local, Ns);

    private static int ExportPoints(EditContext c, XElement root, string group)
    {
        HashSet<uint>? only = null;
        if (!SameName(group, "all"))
        {
            CivilDb.PointGroup? pg = null;
            foreach (ObjectId id in c.Civ.PointGroups)
                if (c.Tr.GetObject(id, OpenMode.ForRead) is CivilDb.PointGroup g && SameName(g.Name, group)) pg = g;
            if (pg == null) throw new ArgumentException($"landxml_export: point group '{group}' not found. Use list_point_groups.");
            only = new HashSet<uint>(pg.GetPointNumbers());
        }
        var el = new XElement(X("CgPoints"));
        int n = 0;
        foreach (ObjectId id in c.Civ.CogoPoints)
        {
            var pt = (CivilDb.CogoPoint)c.Tr.GetObject(id, OpenMode.ForRead);
            if (only != null && !only.Contains(pt.PointNumber)) continue;
            var cg = new XElement(X("CgPoint"), new XAttribute("name", pt.PointNumber.ToString(Inv)), NEZ(pt.Location));
            string raw = pt.RawDescription ?? "", full = "";
            try { full = pt.FullDescription ?? ""; } catch { }
            if (raw.Length > 0) cg.Add(new XAttribute("code", raw));
            if (full.Length > 0) cg.Add(new XAttribute("desc", full));
            el.Add(cg);
            n++;
        }
        root.Add(el);
        return n;
    }

    private static int ExportSurfaces(EditContext c, XElement root, List<string> names, out int pointCount, out int faceCount)
    {
        var el = new XElement(X("Surfaces"));
        int n = 0; pointCount = 0; faceCount = 0;
        var found = new List<string>();
        foreach (ObjectId id in c.Civ.GetSurfaceIds())
        {
            var s = c.Tr.GetObject(id, OpenMode.ForRead) as CivilDb.Surface;
            if (s == null || !Wanted(names, s.Name)) continue;
            found.Add(s.Name);
            if (s is not CivilDb.TinSurface tin) { c.Warn($"landxml_export: surface '{s.Name}' is not a TIN surface (grid and volume surfaces are skipped)."); continue; }
            var index = new Dictionary<Point3d, int>();
            var pnts = new XElement(X("Pnts"));
            var faces = new XElement(X("Faces"));
            double zMin = double.MaxValue, zMax = double.MinValue;
            int Id(Point3d q)
            {
                if (index.TryGetValue(q, out int k)) return k;
                k = index.Count + 1;
                index[q] = k;
                pnts.Add(new XElement(X("P"), new XAttribute("id", k), NEZ(q)));
                zMin = Math.Min(zMin, q.Z); zMax = Math.Max(zMax, q.Z);
                return k;
            }
            foreach (CivilDb.TinSurfaceTriangle t in tin.GetTriangles(false))
            {
                int a = Id(t.Vertex1.Location), b = Id(t.Vertex2.Location), d = Id(t.Vertex3.Location);
                faces.Add(new XElement(X("F"), $"{a} {b} {d}"));
                faceCount++;
            }
            if (index.Count == 0) { c.Warn($"landxml_export: surface '{s.Name}' has no triangles; skipped."); continue; }
            pointCount += index.Count;
            var def = new XElement(X("Definition"), new XAttribute("surfType", "TIN"), new XAttribute("elevMin", F(zMin)), new XAttribute("elevMax", F(zMax)), pnts, faces);
            var surf = new XElement(X("Surface"), new XAttribute("name", s.Name), def);
            if (!string.IsNullOrEmpty(s.Description)) surf.Add(new XAttribute("desc", s.Description));
            el.Add(surf);
            n++;
        }
        foreach (var want in names.Where(w => !found.Any(f => SameName(f, w))))
            throw new ArgumentException($"landxml_export: surface '{want}' not found. Use list_surfaces.");
        root.Add(el);
        return n;
    }

    private static int ExportAlignments(EditContext c, XElement root, List<string> names, bool withProfiles, out int profileCount)
    {
        var el = new XElement(X("Alignments"));
        int n = 0; profileCount = 0;
        var found = new List<string>();
        foreach (var al in Alignments(c.Civ, c.Tr))
        {
            if (!Wanted(names, al.Name)) continue;
            found.Add(al.Name);
            var geom = new XElement(X("CoordGeom"));
            for (int i = 0; i < al.Entities.Count; i++)
            {
                var ent = al.Entities.GetEntityByOrder(i);
                for (int k = 0; k < ent.SubEntityCount; k++)
                {
                    var g = SubEntity(al, ent[k]);
                    if (g != null) geom.Add(g);
                }
            }
            var a = new XElement(X("Alignment"), new XAttribute("name", al.Name), new XAttribute("length", F(al.Length)),
                                 new XAttribute("staStart", F(al.StartingStation)), geom);
            if (!string.IsNullOrEmpty(al.Description)) a.Add(new XAttribute("desc", al.Description));
            if (withProfiles)
            {
                var profile = new XElement(X("Profile"), new XAttribute("name", al.Name));
                foreach (ObjectId pid in al.GetProfileIds())
                {
                    var pr = (CivilDb.Profile)c.Tr.GetObject(pid, OpenMode.ForRead);
                    var x = ProfileElement(pr);
                    if (x == null) { c.Warn($"landxml_export: profile '{pr.Name}' of '{al.Name}' has fewer than 2 PVIs; skipped."); continue; }
                    profile.Add(x);
                    profileCount++;
                }
                if (profile.HasElements) a.Add(profile);
            }
            el.Add(a);
            n++;
        }
        foreach (var want in names.Where(w => !found.Any(f => SameName(f, w))))
            throw new ArgumentException($"landxml_export: alignment '{want}' not found. Use list_alignments.");
        root.Add(el);
        return n;
    }

    /// <summary>Plan direction of the alignment at a station (unit vector), from two nearby points.</summary>
    private static Vector2d Direction(CivilDb.Alignment al, double station)
    {
        double h = Math.Max(1e-4, al.Length * 1e-7);
        double s0 = Math.Max(al.StartingStation, station - h), s1 = Math.Min(al.EndingStation, station + h);
        double x0 = 0, y0 = 0, x1 = 0, y1 = 0;
        al.PointLocation(s0, 0, ref x0, ref y0);
        al.PointLocation(s1, 0, ref x1, ref y1);
        var v = new Vector2d(x1 - x0, y1 - y0);
        return v.Length > 0 ? v.GetNormal() : v;
    }

    private static Point2d? Intersect(Point2d a, Vector2d da, Point2d b, Vector2d db)
    {
        double den = da.X * db.Y - da.Y * db.X;
        if (Math.Abs(den) < 1e-12) return null;
        double t = ((b.X - a.X) * db.Y - (b.Y - a.Y) * db.X) / den;
        return new Point2d(a.X + da.X * t, a.Y + da.Y * t);
    }

    private static XElement? SubEntity(CivilDb.Alignment al, CivilDb.AlignmentSubEntity s)
    {
        switch (s)
        {
            case CivilDb.AlignmentSubEntityLine:
                return new XElement(X("Line"), new XAttribute("staStart", F(s.StartStation)), new XAttribute("length", F(s.Length)),
                    new XElement(X("Start"), NE(s.StartPoint)), new XElement(X("End"), NE(s.EndPoint)));
            case CivilDb.AlignmentSubEntityArc a:
            {
                Point2d? pi = null;
                try { pi = a.PIPoint; } catch { /* computed below */ }
                pi ??= Intersect(a.StartPoint, Direction(al, s.StartStation), a.EndPoint, Direction(al, s.EndStation));
                var x = new XElement(X("Curve"), new XAttribute("rot", a.Clockwise ? "cw" : "ccw"), new XAttribute("crvType", "arc"),
                    new XAttribute("radius", F(a.Radius)), new XAttribute("length", F(s.Length)), new XAttribute("staStart", F(s.StartStation)),
                    new XElement(X("Start"), NE(a.StartPoint)), new XElement(X("Center"), NE(a.CenterPoint)), new XElement(X("End"), NE(a.EndPoint)));
                if (pi != null) x.Add(new XElement(X("PI"), NE(pi.Value)));
                return x;
            }
            case CivilDb.AlignmentSubEntitySpiral sp:
            {
                var pi = Intersect(sp.StartPoint, Direction(al, s.StartStation), sp.EndPoint, Direction(al, s.EndStation));
                string turn = "";
                try { turn = sp.Direction.ToString(); } catch { }
                string type = "clothoid";
                try { type = sp.SpiralDefinition.ToString().ToLowerInvariant(); } catch { }
                var x = new XElement(X("Spiral"), new XAttribute("length", F(s.Length)),
                    new XAttribute("radiusStart", F(Radius(sp.RadiusIn))), new XAttribute("radiusEnd", F(Radius(sp.RadiusOut))),
                    new XAttribute("rot", turn.IndexOf("left", StringComparison.OrdinalIgnoreCase) >= 0 ? "ccw" : "cw"),
                    new XAttribute("spiType", type), new XAttribute("staStart", F(s.StartStation)),
                    new XElement(X("Start"), NE(sp.StartPoint)));
                if (pi != null) x.Add(new XElement(X("PI"), NE(pi.Value)));
                x.Add(new XElement(X("End"), NE(sp.EndPoint)));
                return x;
            }
        }
        return null;
    }

    private static double Radius(double r) => !double.IsFinite(r) || r <= 0 || r > 1e10 ? double.PositiveInfinity : r;

    /// <summary>A surface (existing ground) profile as ProfSurf points, any other profile as ProfAlign PVIs and curves.</summary>
    private static XElement? ProfileElement(CivilDb.Profile pr)
    {
        if (pr.PVIs.Count < 2) return null;
        if (pr.ProfileType.ToString() == "EG")
            return new XElement(X("ProfSurf"), new XAttribute("name", pr.Name),
                new XElement(X("PntList2D"), string.Join(" ", Enumerable.Range(0, pr.PVIs.Count).Select(i => $"{F(pr.PVIs[i].Station)} {F(pr.PVIs[i].Elevation)}"))));
        var x = new XElement(X("ProfAlign"), new XAttribute("name", pr.Name));
        for (int i = 0; i < pr.PVIs.Count; i++)
        {
            var v = pr.PVIs[i];
            string pos = $"{F(v.Station)} {F(v.Elevation)}";
            x.Add(v.VerticalCurve switch
            {
                CivilDb.ProfileParabolaSymmetric sp => new XElement(X("ParaCurve"), new XAttribute("length", F(sp.Length)), pos),
                CivilDb.ProfileParabolaAsymmetric ap => new XElement(X("UnsymParaCurve"), new XAttribute("lengthIn", F(ap.AsymmetricLength1)),
                                                                     new XAttribute("lengthOut", F(ap.AsymmetricLength2)), pos),
                CivilDb.ProfileCircular cc => new XElement(X("CircCurve"), new XAttribute("length", F(cc.Length)), new XAttribute("radius", F(cc.Radius)), pos),
                _ => new XElement(X("PVI"), pos),
            });
        }
        return x;
    }

    private static int ExportNetworks(EditContext c, XElement root, List<string> names, string netType, out int structCount, out int pipeCount)
    {
        var el = new XElement(X("PipeNetworks"));
        int n = 0; structCount = 0; pipeCount = 0;
        var found = new List<string>();
        foreach (ObjectId nid in c.Civ.GetPipeNetworkIds())
        {
            var net = (CivilDb.Network)c.Tr.GetObject(nid, OpenMode.ForRead);
            if (!Wanted(names, net.Name)) continue;
            found.Add(net.Name);
            var pipes = net.GetPipeIds().Cast<ObjectId>().Select(id => (CivilDb.Pipe)c.Tr.GetObject(id, OpenMode.ForRead)).ToList();
            var structs = net.GetStructureIds().Cast<ObjectId>().Select(id => (CivilDb.Structure)c.Tr.GetObject(id, OpenMode.ForRead)).ToList();
            var structName = structs.ToDictionary(s => s.ObjectId, s => s.Name);
            // inverts at each structure: (pipe name, invert, in / out), from each pipe's ends and its flow direction
            var inverts = new Dictionary<ObjectId, List<(string Pipe, double Elev, string Dir)>>();
            var pipeEls = new XElement(X("Pipes"));
            foreach (var pipe in pipes)
            {
                double half;
                try { half = GravityRead.InnerHalfHeight(pipe); } catch { half = 0; }
                bool reversed = false;
                try { reversed = pipe.FlowDirection.ToString().IndexOf("EndToStart", StringComparison.OrdinalIgnoreCase) >= 0; } catch { }
                ObjectId up = reversed ? pipe.EndStructureId : pipe.StartStructureId, down = reversed ? pipe.StartStructureId : pipe.EndStructureId;
                Point3d a = reversed ? pipe.EndPoint : pipe.StartPoint, b = reversed ? pipe.StartPoint : pipe.EndPoint;
                double len = new Point2d(a.X, a.Y).GetDistanceTo(new Point2d(b.X, b.Y));
                var x = new XElement(X("Pipe"), new XAttribute("name", pipe.Name));
                if (!up.IsNull && structName.TryGetValue(up, out var su)) x.Add(new XAttribute("refStart", su));
                if (!down.IsNull && structName.TryGetValue(down, out var sd)) x.Add(new XAttribute("refEnd", sd));
                x.Add(new XAttribute("length", F(len)));
                if (len > 0) x.Add(new XAttribute("slope", F((a.Z - b.Z) / len)));
                if (!string.IsNullOrEmpty(pipe.Description)) x.Add(new XAttribute("desc", pipe.Description));
                double thick = 0;
                try { thick = pipe.WallThickness; } catch { }
                if (pipe.CrossSectionalShape == CivilDb.SweptShapeType.Circular)
                    x.Add(new XElement(X("CircPipe"), new XAttribute("diameter", F(pipe.InnerDiameterOrWidth)), new XAttribute("thickness", F(thick))));
                else
                    x.Add(new XElement(X("RectPipe"), new XAttribute("height", F(pipe.InnerHeight)), new XAttribute("width", F(pipe.InnerDiameterOrWidth)),
                                       new XAttribute("thickness", F(thick))));
                pipeEls.Add(x);
                pipeCount++;
                void Add(ObjectId s, double z, string dir)
                {
                    if (s.IsNull) return;
                    if (!inverts.TryGetValue(s, out var list)) inverts[s] = list = new List<(string, double, string)>();
                    list.Add((pipe.Name, z - half, dir));
                }
                Add(up, a.Z, "out");
                Add(down, b.Z, "in");
            }
            var structEls = new XElement(X("Structs"));
            foreach (var s in structs)
            {
                var x = new XElement(X("Struct"), new XAttribute("name", s.Name), new XAttribute("elevRim", F(s.RimElevation)),
                                     new XAttribute("elevSump", F(s.SumpElevation)));
                if (!string.IsNullOrEmpty(s.Description)) x.Add(new XAttribute("desc", s.Description));
                x.Add(new XElement(X("Center"), NE(s.Location)));
                double dia = 0;
                try { dia = s.InnerDiameterOrWidth; } catch { }
                if (dia > 0) x.Add(new XElement(X("CircStruct"), new XAttribute("diameter", F(dia))));
                if (inverts.TryGetValue(s.ObjectId, out var list))
                    foreach (var (pipeName, elev, dir) in list)
                        x.Add(new XElement(X("Invert"), new XAttribute("elev", F(elev)), new XAttribute("flowDir", dir), new XAttribute("refPipe", pipeName)));
                structEls.Add(x);
                structCount++;
            }
            el.Add(new XElement(X("PipeNetwork"), new XAttribute("name", net.Name), new XAttribute("pipeNetType", netType), structEls, pipeEls));
            n++;
        }
        foreach (var want in names.Where(w => !found.Any(f => SameName(f, w))))
            throw new ArgumentException($"landxml_export: pipe network '{want}' not found. Use list_pipe_networks.");
        root.Add(el);
        return n;
    }

    // ======================================================================== import

    private static IEnumerable<XElement> Kids(XElement e, string local) => e.Elements().Where(x => x.Name.LocalName == local);
    private static XElement? Kid(XElement e, string local) => e.Elements().FirstOrDefault(x => x.Name.LocalName == local);
    private static double? Num(XElement e, string attr) =>
        e.Attribute(attr) is { } a && double.TryParse(a.Value, NumberStyles.Float, Inv, out double v) ? v : null;
    private static double[] Nums(string? text) =>
        (text ?? "").Split(new[] { ' ', '\t', '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(t => double.Parse(t, NumberStyles.Float, Inv)).ToArray();

    /// <summary>"N E" or "N E Z" text as a drawing point (X = easting).</summary>
    private static Point3d? Pnt(XElement? e)
    {
        if (e == null) return null;
        var v = Nums(e.Value);
        return v.Length >= 2 ? new Point3d(v[1], v[0], v.Length > 2 ? v[2] : 0) : null;
    }

    private static object LandXmlImport(EditContext c, JsonElement p)
    {
        const string op = "landxml_import";
        string path = NeedFullPath(p, "path", op);
        if (!File.Exists(path)) throw new ArgumentException($"{op}: file not found: {path}");
        var surfaces = Names(p, "surfaces");
        var alignments = Names(p, "alignments");
        bool points = BoolParam(p, "points") ?? false;
        if (surfaces == null && alignments == null && !points)
            throw new ArgumentException($"{op}: give surfaces and / or alignments (a list of names, or \"all\") and / or points: true.");
        bool profiles = BoolParam(p, "profiles") ?? true;

        XDocument doc;
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using (var reader = XmlReader.Create(path, settings)) doc = XDocument.Load(reader);
        var root = doc.Root ?? throw new ArgumentException($"{op}: {Path.GetFileName(path)} is empty.");
        if (root.Name.LocalName != "LandXML") throw new ArgumentException($"{op}: {Path.GetFileName(path)} is not a LandXML file.");

        var result = new Dictionary<string, object?>();
        if (surfaces != null) result["surfaces"] = ImportSurfaces(c, p, root, path, surfaces);
        if (alignments != null) result["alignments"] = ImportAlignments(c, p, root, alignments, profiles);
        if (points) result["points"] = ImportPoints(c, root);
        if (Kids(root, "PipeNetworks").Any())
            c.Warn($"{op}: the file holds pipe networks; they are not imported (build networks with sewergems_import / watergems_import, or Civil 3D's Import LandXML).");
        return result;
    }

    private static List<object> ImportSurfaces(EditContext c, JsonElement p, XElement root, string path, List<string> names)
    {
        var inFile = Kids(root, "Surfaces").SelectMany(s => Kids(s, "Surface")).Select(s => (string?)s.Attribute("name") ?? "").Where(n => n.Length > 0).ToList();
        foreach (var want in names.Where(w => !inFile.Any(f => SameName(f, w))))
            throw new ArgumentException($"landxml_import: surface '{want}' is not in the file. It has: {string.Join(", ", inFile)}.");
        var done = new List<object>();
        foreach (var name in inFile.Where(n => Wanted(names, n)))
        {
            RequireNewName<CivilDb.Surface>(c.Tr, c.Civ.GetSurfaceIds(), name, "A surface");
            var id = CivilDb.TinSurface.CreateFromLandXML(c.Db, name, path, name);
            done.Add(new { surface = name, handle = H(id) });
        }
        return done;
    }

    private static int ImportPoints(EditContext c, XElement root)
    {
        int n = 0;
        foreach (var cg in Kids(root, "CgPoints").SelectMany(s => Kids(s, "CgPoint")))
        {
            if (Pnt(cg) is not Point3d at) continue;   // a point that only refers to another (pntRef) has no coordinates
            string desc = (string?)cg.Attribute("desc") ?? (string?)cg.Attribute("code") ?? "";
            var id = c.Civ.CogoPoints.Add(at, desc, true);
            if ((string?)cg.Attribute("name") is { Length: > 0 } name && !uint.TryParse(name, out _))
            {
                try { ((CivilDb.CogoPoint)c.Tr.GetObject(id, OpenMode.ForWrite)).PointName = name; } catch { /* name taken */ }
            }
            n++;
        }
        return n;
    }

    /// <summary>One plan element of CoordGeom: its ends and travel directions; for curves the radius, for spirals the length.</summary>
    private sealed record Elem(string Kind, Point2d Start, Point2d End, Vector2d DirStart, Vector2d DirEnd, double Radius, double Length);

    private static Vector2d Turn(Vector2d radial, bool ccw) => ccw ? new Vector2d(-radial.Y, radial.X) : new Vector2d(radial.Y, -radial.X);

    private static List<Elem> ParseGeometry(XElement geom, string alignment, List<string> problems)
    {
        var list = new List<Elem>();
        foreach (var e in geom.Elements())
        {
            var s3 = Pnt(Kid(e, "Start")); var e3 = Pnt(Kid(e, "End"));
            if (s3 == null || e3 == null) { problems.Add($"{alignment}: a {e.Name.LocalName} without Start / End was skipped."); continue; }
            var s = new Point2d(s3.Value.X, s3.Value.Y); var en = new Point2d(e3.Value.X, e3.Value.Y);
            switch (e.Name.LocalName)
            {
                case "Line":
                    var d = (en - s); if (d.Length < 1e-9) continue;
                    list.Add(new Elem("line", s, en, d.GetNormal(), d.GetNormal(), 0, d.Length));
                    break;
                case "Curve":
                {
                    var c3 = Pnt(Kid(e, "Center"));
                    bool ccw = !SameName((string?)e.Attribute("rot"), "cw");
                    double r = Num(e, "radius") ?? (c3 != null ? new Point2d(c3.Value.X, c3.Value.Y).GetDistanceTo(s) : 0);
                    if (c3 == null || r <= 0) { problems.Add($"{alignment}: a curve without Center / radius was skipped."); continue; }
                    var cc = new Point2d(c3.Value.X, c3.Value.Y);
                    list.Add(new Elem("curve", s, en, Turn(s - cc, ccw).GetNormal(), Turn(en - cc, ccw).GetNormal(), r, Num(e, "length") ?? 0));
                    break;
                }
                case "Spiral":
                {
                    var pi3 = Pnt(Kid(e, "PI"));
                    if (pi3 == null) { problems.Add($"{alignment}: a spiral without PI was skipped."); continue; }
                    var pi = new Point2d(pi3.Value.X, pi3.Value.Y);
                    double r1 = Num(e, "radiusStart") ?? double.PositiveInfinity, r2 = Num(e, "radiusEnd") ?? double.PositiveInfinity;
                    if (((string?)e.Attribute("radiusStart")) == "INF") r1 = double.PositiveInfinity;
                    if (((string?)e.Attribute("radiusEnd")) == "INF") r2 = double.PositiveInfinity;
                    list.Add(new Elem("spiral", s, en, (pi - s).GetNormal(), (en - pi).GetNormal(), Math.Min(r1, r2), Num(e, "length") ?? 0));
                    break;
                }
                default:
                    problems.Add($"{alignment}: element {e.Name.LocalName} is not supported and was skipped.");
                    break;
            }
        }
        return list;
    }

    /// <summary>PIs and per-PI curves of the geometry: two lines meeting directly give a PI at their corner; a run of
    /// curves / spirals between two lines gives one PI at the intersection of those lines, with the run's radius and
    /// spiral lengths. curves[i] belongs to pis[i + 1].</summary>
    private static (List<Point2d> Pis, List<(double Radius, double SpIn, double SpOut)?> Curves) ToPis(List<Elem> g, string alignment, List<string> problems)
    {
        var pis = new List<Point2d> { g[0].Start };
        var curves = new List<(double, double, double)?>();
        if (g[0].Kind != "line") problems.Add($"{alignment}: starts with a {g[0].Kind}; it was replaced by a tangent from its start.");
        int k = 0;
        while (k < g.Count)
        {
            if (g[k].Kind != "line") { k++; continue; }
            int next = k + 1;
            if (next >= g.Count) break;
            if (g[next].Kind == "line")
            {
                if ((g[k].DirEnd - g[next].DirStart).Length > 1e-9) { pis.Add(g[k].End); curves.Add(null); }
                k = next;
                continue;
            }
            int j = next;
            while (j < g.Count && g[j].Kind != "line") j++;
            if (j == g.Count) { problems.Add($"{alignment}: ends with a {g[^1].Kind}; it was replaced by a tangent to its end."); break; }
            var run = g.GetRange(next, j - next);
            var pi = Intersect(g[k].End, g[k].DirEnd, g[j].Start, g[j].DirStart);
            if (pi == null) { problems.Add($"{alignment}: the curve after {g[k].End} joins parallel tangents; it was skipped."); k = j; continue; }
            var arcs = run.Where(r => r.Kind == "curve").ToList();
            if (arcs.Count == 0)
            {
                problems.Add($"{alignment}: spirals without a curve between them at {pi}; replaced by a sharp PI.");
                pis.Add(pi.Value); curves.Add(null);
            }
            else
            {
                if (arcs.Count > 1) problems.Add($"{alignment}: a compound / reverse curve at {pi} became one curve of radius {R3(arcs[0].Radius)}.");
                double spIn = run[0].Kind == "spiral" ? run[0].Length : 0, spOut = run.Count > 1 && run[^1].Kind == "spiral" ? run[^1].Length : 0;
                pis.Add(pi.Value); curves.Add((arcs[0].Radius, spIn, spOut));
            }
            k = j;
        }
        pis.Add(g[^1].End);
        return (pis, curves);
    }

    private static List<object> ImportAlignments(EditContext c, JsonElement p, XElement root, List<string> names, bool withProfiles)
    {
        var inFile = Kids(root, "Alignments").SelectMany(s => Kids(s, "Alignment")).ToList();
        foreach (var want in names.Where(w => !inFile.Any(a => SameName((string?)a.Attribute("name"), w))))
            throw new ArgumentException($"landxml_import: alignment '{want}' is not in the file. It has: {string.Join(", ", inFile.Select(a => (string?)a.Attribute("name")))}.");
        var done = new List<object>();
        foreach (var xa in inFile)
        {
            string name = (string?)xa.Attribute("name") ?? "";
            if (name.Length == 0 || !Wanted(names, name)) continue;
            RequireNewName<CivilDb.Alignment>(c.Tr, AllAlignmentIds(c.Civ, c.Tr), name, "An alignment");
            var problems = new List<string>();
            var geom = Kid(xa, "CoordGeom") ?? throw new ArgumentException($"landxml_import: alignment '{name}' has no CoordGeom.");
            var elems = ParseGeometry(geom, name, problems);
            if (elems.Count == 0) throw new ArgumentException($"landxml_import: alignment '{name}' has no usable geometry.");
            var (pis, curves) = ToPis(elems, name, problems);

            var id = CivilDb.Alignment.Create(c.Civ, name, ObjectId.Null, c.Layer(p),
                Styles.Id(c.Civ.Styles.AlignmentStyles, StrParam(p, "style"), "alignment style"),
                Styles.Id(c.Civ.Styles.LabelSetStyles.AlignmentLabelSetStyles, StrParam(p, "label_set"), "alignment label set"));
            var al = (CivilDb.Alignment)c.Tr.GetObject(id, OpenMode.ForWrite);
            var tangents = new List<CivilDb.AlignmentLine>();
            for (int i = 0; i + 1 < pis.Count; i++)
                tangents.Add(al.Entities.AddFixedLine(new Point3d(pis[i].X, pis[i].Y, 0), new Point3d(pis[i + 1].X, pis[i + 1].Y, 0)));
            int made = 0;
            for (int i = 0; i + 1 < tangents.Count && i < curves.Count; i++)
            {
                if (curves[i] is not { } cv) continue;
                var (r, s1, s2) = cv;
                try
                {
                    if (s1 > 0 || s2 > 0)
                        al.Entities.AddFreeSCS(tangents[i].EntityId, tangents[i + 1].EntityId, s1, s2, CivilDb.SpiralParamType.Length, r, false, Autodesk.Civil.SpiralType.Clothoid);
                    else
                        al.Entities.AddFreeCurve(tangents[i].EntityId, tangents[i + 1].EntityId, r, CivilDb.CurveParamType.Radius, false, CivilDb.CurveType.Compound);
                    made++;
                }
                catch (Exception ex) { problems.Add($"{name}: no curve at PI {i + 2} (radius {R3(r)}): {ex.Message}"); }
            }
            if (Num(xa, "staStart") is double sta) { try { al.ReferencePointStation = sta; } catch (Exception ex) { problems.Add($"{name}: start station {sta} not set: {ex.Message}"); } }
            if ((string?)xa.Attribute("desc") is { Length: > 0 } d) al.Description = d;
            if (Num(xa, "length") is double len && Math.Abs(len - al.Length) > Math.Max(0.01, len * 1e-5))
                problems.Add($"{name}: length {R3(al.Length)} differs from the file's {R3(len)}; check the geometry.");

            var profs = new List<object>();
            if (withProfiles)
                foreach (var pa in Kids(xa, "Profile").SelectMany(x => Kids(x, "ProfAlign")))
                {
                    string pname = (string?)pa.Attribute("name") ?? name + " profile";
                    try { profs.Add(ImportProfile(c, p, al, pa, pname)); }
                    catch (Exception ex) { problems.Add($"{name}: profile '{pname}' not imported: {ex.Message}"); }
                }
            int surfaceProfiles = Kids(xa, "Profile").SelectMany(x => Kids(x, "ProfSurf")).Count();
            if (surfaceProfiles > 0)
                problems.Add($"{name}: {surfaceProfiles} surface profile(s) not imported; make them from the surface with profile_from_surface.");
            foreach (var w in problems) c.Warn("landxml_import: " + w);
            done.Add(new { alignment = name, handle = H(id), pis = pis.Count, curves = made, length = R3(al.Length), profiles = profs, warnings = problems.Count });
        }
        return done;
    }

    private static object ImportProfile(EditContext c, JsonElement p, CivilDb.Alignment al, XElement pa, string name)
    {
        var specs = new List<AlignmentOps.PviSpec>();
        foreach (var e in pa.Elements())
        {
            var v = Nums(e.Value);
            if (v.Length < 2) continue;
            specs.Add(e.Name.LocalName switch
            {
                "ParaCurve" => new AlignmentOps.PviSpec(v[0], v[1], "parabola", Num(e, "length"), null, null, null, true),
                "UnsymParaCurve" => new AlignmentOps.PviSpec(v[0], v[1], "asymmetric", null, null, null,
                                                             new[] { Num(e, "lengthIn") ?? 0, Num(e, "lengthOut") ?? 0 }, true),
                "CircCurve" => new AlignmentOps.PviSpec(v[0], v[1], "circular", Num(e, "length"), null, Num(e, "radius"), null, true),
                _ => new AlignmentOps.PviSpec(v[0], v[1], "none", null, null, null, null),
            });
        }
        specs = specs.OrderBy(s => s.Station).ToList();
        if (specs.Count < 2) throw new ArgumentException("fewer than 2 PVIs");
        RequireNewName<CivilDb.Profile>(c.Tr, al.GetProfileIds(), name, "A profile");
        var id = CivilDb.Profile.CreateByLayout(name, al.ObjectId, c.Layer(p),
            Styles.Id(c.Civ.Styles.ProfileStyles, null, "profile style"),
            Styles.Id(c.Civ.Styles.LabelSetStyles.ProfileLabelSetStyles, null, "profile label set"));
        var pr = (CivilDb.Profile)c.Tr.GetObject(id, OpenMode.ForWrite);
        foreach (var s in specs) pr.PVIs.AddPVI(s.Station, s.Elevation!.Value);
        // curves the file gives without their size are left as plain PVIs rather than failing the whole import
        var curves = AlignmentOps.ApplyCurves(c, pr, specs.Where(s => s.Curve == "parabola" ? s.Length > 0
                                                              : s.Curve == "circular" ? s.Radius > 0 || s.Length > 0
                                                              : s.Curve == "asymmetric" ? s.Lengths!.All(l => l > 0) : true));
        return new { profile = name, handle = H(id), pvis = specs.Count, curves = curves.Count };
    }
}
