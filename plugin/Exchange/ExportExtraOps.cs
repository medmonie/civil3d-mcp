using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace C3dMcpBridge;

/// <summary>
/// Second round of file exchange (0.31): a surface to DEM (GeoTIFF), XYZ, STL or OBJ (surface_export); the drawing as plain
/// AutoCAD (autocad_export, Civil 3D's -EXPORTTOAUTOCAD); the drawing as a Navisworks cache (nwc_export, NWCOUT of the
/// Navisworks exporter, refused when the exporter for this release is not installed); and file_info, a read that tells
/// whether a file exists, how big it is and when it was written (to check the command-line exports, which finish after
/// the reply).
/// </summary>
internal static class ExportExtraOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["surface_export"] = SurfaceExport;
        ops["autocad_export"] = AutocadExport;
        ops["nwc_export"] = NwcExport;
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string N(double v) => v.ToString("0.######", Inv);

    // ---------------------------------------------------------------- surface -> DEM / XYZ / STL / OBJ

    private static object SurfaceExport(EditContext c, JsonElement p)
    {
        const string op = "surface_export";
        string path = NeedFullPath(p, "path", op, write: true);
        string ext = Path.GetExtension(path).ToLowerInvariant();
        string format = ext switch
        {
            ".tif" or ".tiff" => "dem",
            ".xyz" or ".txt" or ".csv" or ".pts" => "xyz",
            ".stl" => "stl",
            ".obj" => "obj",
            _ => throw new ArgumentException($"{op}: path must end in .tif (DEM, GeoTIFF), .xyz / .txt / .csv (points), .stl or .obj."),
        };
        DocumentOps.CheckWritable(p, op, path);
        string name = NeedStr(p, "surface");
        var s = FindSurface(c.Civ, c.Tr, name);

        if (format == "dem")
        {
            double spacing = DblParam(p, "grid_spacing") ?? throw new ArgumentException($"{op}: a DEM needs grid_spacing (drawing units, e.g. 1.0).");
            if (!(spacing > 0)) throw new ArgumentException($"{op}: grid_spacing must be greater than 0.");
            string elevation = Choice(p, "elevation", "sample", "sample", "average");
            // ExportToDEM refuses an empty code (live run 2): the drawing's own system, else the one given, else refused.
            string own = GeoRead.Code(c.Civ.Settings.DrawingSettings.UnitZoneSettings);
            string cs = own.Length > 0 ? own : (StrParam(p, "coordinate_system") ?? "").Trim();
            if (cs.Length == 0)
                throw new ArgumentException($"{op}: the drawing has no coordinate system, and a DEM needs one: pass coordinate_system "
                                            + "(a code from list_coordinate_systems, e.g. UTM84-36N), or set it first with coordinate_system_set.");
            double? nullZ = DblParam(p, "null_elevation");
            var db = c.Db; var sid = s.ObjectId; string sname = s.Name;
            c.AfterCommit.Add(() =>
            {
                if (File.Exists(path)) File.Delete(path);
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var surf = (CivilDb.Surface)tr.GetObject(sid, OpenMode.ForRead);
                    ExportDem(surf, path, cs, spacing, elevation, nullZ, op);
                    tr.Commit();
                }
                if (!File.Exists(path)) throw new InvalidOperationException($"{op}: Civil 3D wrote no file at {path}.");
                Audit.Write(op, new { path, surface = sname, format, spacing });
            });
            return new
            {
                queued = true, path, surface = sname, format = "dem (GeoTIFF)", grid_spacing = spacing, elevation, coordinate_system = cs,
                note = "Written after the batch is committed. The drawing's coordinate system is used when it has one (coordinate_system only fills in when it has none).",
            };
        }

        if (s is not CivilDb.TinSurface tin)
            throw new ArgumentException($"{op}: '{s.Name}' is not a TIN surface; XYZ / STL / OBJ come from TIN triangles. Export it as a DEM (.tif) instead.");
        int max = IntParam(p, "max_triangles", 2000000, 1, 20000000);
        var index = new Dictionary<Point3d, int>();
        var verts = new List<Point3d>();
        var faces = new List<(int A, int B, int C)>();
        int Id(Point3d q)
        {
            if (index.TryGetValue(q, out int k)) return k;
            k = verts.Count;
            index[q] = k;
            verts.Add(q);
            return k;
        }
        foreach (CivilDb.TinSurfaceTriangle t in tin.GetTriangles(false))
        {
            if (faces.Count >= max) throw new ArgumentException($"{op}: '{s.Name}' has more than {max} triangles; raise max_triangles.");
            Point3d a = t.Vertex1.Location, b = t.Vertex2.Location, d = t.Vertex3.Location;
            // every face counter-clockwise seen from above, so its normal points up
            double cross = (b.X - a.X) * (d.Y - a.Y) - (b.Y - a.Y) * (d.X - a.X);
            faces.Add(cross >= 0 ? (Id(a), Id(b), Id(d)) : (Id(a), Id(d), Id(b)));
        }
        if (faces.Count == 0) throw new ArgumentException($"{op}: '{s.Name}' has no triangles.");

        // STL stores 32-bit floats: world coordinates (e.g. 3 500 000 m) lose centimetres, so STL is written relative to a
        // local origin (the lower-left corner of the surface unless origin is given); OBJ and XYZ keep full coordinates
        // unless an origin is given.
        var given = OptPt(p, "origin", op);
        Vector3d shift = given is Point3d o ? o.GetAsVector()
                       : format == "stl" ? new Vector3d(verts.Min(v => v.X), verts.Min(v => v.Y), 0) : new Vector3d(0, 0, 0);
        char sep = Choice(p, "delimiter", ext == ".csv" ? "," : "space", "space", ",", ";", "tab") switch { "space" => ' ', "tab" => '\t', var d => d[0] };
        string sname2 = s.Name;
        c.AfterCommit.Add(() =>
        {
            switch (format)
            {
                case "xyz": WriteXyz(path, verts, shift, sep); break;
                case "stl": WriteStl(path, verts, faces, shift, sname2); break;
                default: WriteObj(path, verts, faces, shift, sname2); break;
            }
            Audit.Write(op, new { path, surface = sname2, format, points = verts.Count, triangles = faces.Count });
        });
        return new
        {
            queued = true, path, surface = s.Name, format, points = verts.Count, triangles = format == "xyz" ? (int?)null : faces.Count,
            origin = shift.Length > 0 ? new[] { R3(shift.X), R3(shift.Y), R3(shift.Z) } : null,
            note = format switch
            {
                "xyz" => "Written after the batch is committed: one 'X Y Z' line per triangle vertex (points outside the triangulation are not included).",
                "stl" => "Binary STL written after the batch is committed, in drawing units, relative to origin (STL stores 32-bit floats). Faces point up.",
                _ => "Wavefront OBJ written after the batch is committed, in drawing units" + (shift.Length > 0 ? ", relative to origin." : ", full coordinates."),
            },
        };
    }

    private static double R3(double v) => Math.Round(v, 3);

    /// <summary>Surface.ExportToDEM, called by name: its enum (ExportDetermineElevationType) and overloads have moved
    /// between releases, so the call is matched at run time.</summary>
    private static void ExportDem(CivilDb.Surface s, string path, string cs, double spacing, string elevation, double? nullZ, string op)
    {
        var methods = s.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == "ExportToDEM").ToList();
        if (methods.Count == 0) throw new InvalidOperationException($"{op}: this Civil 3D release has no Surface.ExportToDEM.");
        var m = methods.FirstOrDefault(x => x.GetParameters().Length == (nullZ.HasValue ? 6 : 4))
                ?? methods.OrderBy(x => x.GetParameters().Length).First();
        var pars = m.GetParameters();
        var enumType = pars[3].ParameterType;
        string want = elevation == "average" ? "Average" : "SampleSurfaceAtGridPoint";
        string? member = Enum.GetNames(enumType).FirstOrDefault(n => SameName(n, want))
                         ?? Enum.GetNames(enumType).FirstOrDefault(n => n.IndexOf(elevation == "average" ? "Aver" : "Sampl", StringComparison.OrdinalIgnoreCase) >= 0)
                         ?? throw new InvalidOperationException($"{op}: elevation '{elevation}' is not one of {string.Join(", ", Enum.GetNames(enumType))}.");
        var args = new List<object?> { path, cs, spacing, Enum.Parse(enumType, member) };
        if (pars.Length == 6) { args.Add(nullZ.HasValue); args.Add((float)(nullZ ?? 0)); }
        try { m.Invoke(s, args.ToArray()); }
        catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
    }

    private static void WriteXyz(string path, List<Point3d> verts, Vector3d shift, char sep)
    {
        using var w = new StreamWriter(path, false, new UTF8Encoding(false));
        foreach (var v in verts) w.WriteLine($"{N(v.X - shift.X)}{sep}{N(v.Y - shift.Y)}{sep}{N(v.Z - shift.Z)}");
    }

    private static void WriteObj(string path, List<Point3d> verts, List<(int A, int B, int C)> faces, Vector3d shift, string name)
    {
        using var w = new StreamWriter(path, false, new UTF8Encoding(false));
        w.WriteLine($"# Civil 3D surface {name}, exported by the Civil 3D MCP (surface_export)");
        if (shift.Length > 0) w.WriteLine($"# origin {N(shift.X)} {N(shift.Y)} {N(shift.Z)} (add to every vertex for drawing coordinates)");
        w.WriteLine("o " + Regex.Replace(name, @"\s+", "_"));
        foreach (var v in verts) w.WriteLine($"v {N(v.X - shift.X)} {N(v.Y - shift.Y)} {N(v.Z - shift.Z)}");
        foreach (var f in faces) w.WriteLine($"f {f.A + 1} {f.B + 1} {f.C + 1}");
    }

    private static void WriteStl(string path, List<Point3d> verts, List<(int A, int B, int C)> faces, Vector3d shift, string name)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var w = new BinaryWriter(fs);
        var header = new byte[80];
        var text = Encoding.ASCII.GetBytes($"Civil 3D surface {name} origin {N(shift.X)} {N(shift.Y)} {N(shift.Z)}");
        Array.Copy(text, header, Math.Min(80, text.Length));
        // An STL header must not start with "solid" (readers would take it for ASCII STL); "Civil" never does.
        w.Write(header);
        w.Write((uint)faces.Count);
        foreach (var f in faces)
        {
            var a = verts[f.A] - shift; var b = verts[f.B] - shift; var d = verts[f.C] - shift;
            var n = (b - a).CrossProduct(d - a);
            if (n.Length > 0) n = n.GetNormal();
            w.Write((float)n.X); w.Write((float)n.Y); w.Write((float)n.Z);
            foreach (var q in new[] { a, b, d }) { w.Write((float)q.X); w.Write((float)q.Y); w.Write((float)q.Z); }
            w.Write((ushort)0);
        }
    }

    // ---------------------------------------------------------------- command-line exports

    /// <summary>
    /// A path that may be typed on the command line: full, allowed by the file policy, no quote, semicolon, newline or
    /// control character, and an existing file only with overwrite (it is deleted first, so the command asks nothing).
    /// </summary>
    private static string CommandLinePath(JsonElement p, string op, params string[] exts)
    {
        string path = NeedFullPath(p, "path", op, write: true);
        if (!exts.Any(e => SameName(Path.GetExtension(path), e)))
            throw new ArgumentException($"{op}: path must end in {string.Join(" or ", exts)}.");
        CheckTypable(path, op, "it is typed on the command line");
        DocumentOps.CheckWritable(p, op, path);
        return path;
    }

    /// <summary>A path that will be typed on the command line: no quote, semicolon or control character (each would end
    /// the answer early or start another command). One check for every command-line script (exports, -XREF).</summary>
    internal static void CheckTypable(string path, string op, string why)
    {
        if (path.Any(ch => ch == '"' || ch == ';' || char.IsControl(ch)))
            throw new ArgumentException($"{op}: the path cannot contain quotes, semicolons or control characters ({why}).");
    }

    /// <summary>
    /// Send a fixed script to the drawing's command line. It starts with two cancels: the script runs after the reply,
    /// and if the user (or an earlier queued script) has a command open by then, its lines would otherwise be typed as
    /// answers to that command's prompts.
    /// </summary>
    internal static void SendScript(Document doc, string script) => doc.SendStringToExecute("\x03\x03" + script, true, false, true);

    /// <summary>Run 'done' once, when one of the commands named ('|'-separated) ends, is cancelled or fails.</summary>
    internal static void WhenCommandEnds(Document doc, string command, Action done)
    {
        CommandEventHandler? ended = null, other = null;
        void Done(CommandEventArgs e)
        {
            if (!command.Split('|').Any(n => string.Equals(e.GlobalCommandName, n, StringComparison.OrdinalIgnoreCase))) return;
            doc.CommandEnded -= ended; doc.CommandCancelled -= other; doc.CommandFailed -= other;
            try { done(); } catch { /* best effort, after the reply */ }
        }
        ended = (_, e) => Done(e);
        other = (_, e) => Done(e);
        doc.CommandEnded += ended; doc.CommandCancelled += other; doc.CommandFailed += other;
    }

    private static object Queue(EditContext c, string op, string command, string path, string script, object audit, string what)
    {
        var doc = c.Doc;
        string drawing = doc.Name;
        if (SameName(Path.GetFullPath(path), drawing))
            throw new ArgumentException($"{op}: path is the open drawing itself; choose another file name.");
        c.AfterCommit.Add(() =>
        {
            // The command must not find the file (it would ask whether to replace it), but deleting it here lost the
            // user's previous export whenever the queued command then failed or was cancelled. It is moved aside and
            // put back unless the command wrote a new file; if the command never starts, the copy stays next to it.
            string? previous = null;
            if (File.Exists(path))
            {
                previous = path + ".mcp-previous";
                File.Move(path, previous, overwrite: true);
                WhenCommandEnds(doc, command, () =>
                {
                    if (File.Exists(path) && new FileInfo(path).Length > 0) File.Delete(previous);
                    else File.Move(previous, path, overwrite: true);
                });
            }
            Audit.Write(op, audit);
            SendScript(doc, script);
        });
        return new
        {
            queued = true, path, what,
            note = "Runs on Civil 3D's command line after this batch commits, so it finishes after this reply. Check the file with file_info (exists, bytes, modified).",
        };
    }

    /// <summary>
    /// The drawing as plain AutoCAD (Civil 3D's -EXPORTTOAUTOCAD): Civil 3D and AEC objects exploded to lines, text and
    /// blocks, readable without Civil 3D or object enablers. Format is the release's current DWG format.
    /// </summary>
    private static object AutocadExport(EditContext c, JsonElement p)
    {
        const string op = "autocad_export";
        string path = CommandLinePath(p, op, ".dwg");
        bool bind = BoolParam(p, "bind_xrefs") ?? true;
        // Export options prompt: B(ind) Y/N, then Enter for the file name prompt, then the name.
        string script = "_.-EXPORTTOAUTOCAD\n" + (bind ? "" : "_B\n_N\n") + "\n\"" + path + "\"\n";
        return Queue(c, op, "-EXPORTTOAUTOCAD|EXPORTTOAUTOCAD", path, script, new { path, bind_xrefs = bind, drawing = c.Doc.Name },
                     "plain AutoCAD DWG (Civil 3D objects exploded)" + (bind ? ", xrefs bound" : ", xrefs left attached"));
    }

    /// <summary>
    /// The drawing as a Navisworks cache file (NWCOUT of the Navisworks exporter add-in). Refused, with what was found,
    /// when no exporter for this AutoCAD release is installed.
    /// </summary>
    private static object NwcExport(EditContext c, JsonElement p)
    {
        const string op = "nwc_export";
        string path = CommandLinePath(p, op, ".nwc");
        string release = ReleaseSeries();
        var found = NavisworksExporters();
        bool defined = IsCommandDefined("NWCOUT");
        bool fits = found.Any(f => f.Fits);
        if (!defined && !fits)
        {
            string have = found.Count == 0 ? "no Navisworks exporter add-in was found"
                        : "the exporter add-in(s) found are for other releases: " + string.Join(", ", found.Select(f => f.Name));
            throw new InvalidOperationException(
                $"{op}: the NWCOUT command is not available in this Civil 3D ({release}); {have}. Install the AutoCAD part of the "
                + "Navisworks Exporters for this release (Autodesk Access, or the free 'Navisworks NWC Export Utility'), restart Civil 3D and retry. "
                + "Without it, Navisworks can open the saved DWG directly.");
        }
        object filedia = 1;
        try { filedia = CoreApp.GetSystemVariable("FILEDIA"); } catch { }
        // FILEDIA 0 makes NWCOUT ask for the file name on the command line instead of a Save As dialog; put it back after.
        // NWCOUT 2027 with FILEDIA 0 asks one thing, "File name <drawing.nwc>:". A quoted answer was not taken as the name
        // (live run 2: the exporter then tried to write over the open .dwg), so the path is typed bare, which means it
        // cannot hold a space (a space would end the answer).
        if (path.Contains(' '))
            throw new ArgumentException($"{op}: the path cannot contain spaces (NWCOUT's command-line file name prompt ends at a space); use a folder without spaces.");
        // FILEDIA is in the default SYSVARMONITOR list: touch it only when it is not already 0, so a user who works with
        // FILEDIA 0 sees no "System Variable Changed" notice.
        string orig = Convert.ToString(filedia, Inv) ?? "1";
        bool change = orig != "0";
        string script = (change ? "_.FILEDIA\n0\n" : "") + "_NWCOUT\n" + path + "\n" + (change ? "_.FILEDIA\n" + orig + "\n" : "");
        if (change) RestoreAfter(c, "NWCOUT", "FILEDIA", filedia);
        return Queue(c, op, "NWCOUT", path, script, new { path, drawing = c.Doc.Name, release },
                     "Navisworks cache (NWC) of the drawing" + (defined ? "" : " (exporter loads on first use)"));
    }

    /// <summary>
    /// Safety net for a queued command that runs with a system variable changed: when that command ends, is cancelled or
    /// fails, put the variable back if the script's own restore line did not run (a cancelled or failed command can
    /// swallow the rest of the script). The handlers are added after the batch commits and remove themselves.
    /// </summary>
    internal static void RestoreAfter(EditContext c, string command, string sysvar, object value)
    {
        var doc = c.Doc;
        // On a normal end this restores a moment before the script's own restore line, which then changes nothing.
        c.AfterCommit.Add(() => WhenCommandEnds(doc, command, () => Sysvars.Restore(sysvar, value)));
    }

    /// <summary>The running AutoCAD release from ACADVER ("25.0s (LMS Tech)" is R25.0), as a number and as "R25.0".</summary>
    private static double ReleaseNumber()
    {
        try
        {
            var m = Regex.Match(Convert.ToString(CoreApp.GetSystemVariable("ACADVER"), Inv) ?? "", @"^(\d+)\.(\d+)");
            if (m.Success) return int.Parse(m.Groups[1].Value, Inv) + int.Parse(m.Groups[2].Value, Inv) / 10.0;
        }
        catch { /* unknown */ }
        return 0;
    }

    private static string ReleaseSeries() { double r = ReleaseNumber(); return r > 0 ? "R" + r.ToString("0.0", Inv) : "an unknown release"; }

    private static bool IsCommandDefined(string name)
    {
        foreach (var asm in new[] { "accoremgd", "acmgd", "AcCoreMgd", "AcMgd" })
        {
            try
            {
                var t = Type.GetType($"Autodesk.AutoCAD.Internal.Utils, {asm}");
                var m = t?.GetMethod("IsCommandDefined", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
                if (m != null) return m.Invoke(null, new object[] { name }) is true;
            }
            catch { /* try the next assembly */ }
        }
        return false;
    }

    internal sealed record Exporter(string Name, bool Fits);

    /// <summary>Navisworks exporter bundles in the ApplicationPlugins folders, and whether their PackageContents.xml
    /// covers the running release (SeriesMin..SeriesMax).</summary>
    private static List<Exporter> NavisworksExporters()
    {
        var list = new List<Exporter>();
        double now = ReleaseNumber();
        var roots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Autodesk", "ApplicationPlugins"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autodesk", "ApplicationPlugins"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Autodesk", "ApplicationPlugins"),
        };
        var range = new Regex("SeriesMin=\"R(?<min>[\\d.]+)\"[^>]*?SeriesMax=\"R(?<max>[\\d.]+)\"", RegexOptions.IgnoreCase);
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root)) continue;
            foreach (var dir in Directory.EnumerateDirectories(root, "*Navisworks*"))
            {
                bool fits = false;
                try
                {
                    string xml = File.ReadAllText(Path.Combine(dir, "PackageContents.xml"));
                    foreach (Match m in range.Matches(xml))
                    {
                        if (double.TryParse(m.Groups["min"].Value, NumberStyles.Float, Inv, out var lo)
                            && double.TryParse(m.Groups["max"].Value, NumberStyles.Float, Inv, out var hi)
                            && now > 0 && now >= lo - 1e-9 && now <= hi + 1e-9) { fits = true; break; }
                    }
                }
                catch { /* no or unreadable PackageContents.xml */ }
                list.Add(new Exporter(Path.GetFileName(dir), fits));
            }
        }
        return list;
    }

    // ---------------------------------------------------------------- read: file_info

    /// <summary>Whether a file exists, its size and last write time (local); checks exports that finish after the reply.</summary>
    public static object FileInfoRead(JsonElement p)
    {
        const string op = "file_info";
        string path = NeedFullPath(p, "path", op);
        var f = new FileInfo(path);
        if (!f.Exists) return new { path, exists = false, folder_exists = Directory.Exists(f.DirectoryName) };
        return new
        {
            path, exists = true, bytes = f.Length,
            modified = f.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss", Inv),
            age_seconds = (long)(DateTime.Now - f.LastWriteTime).TotalSeconds,
        };
    }
}
