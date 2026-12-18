using System.IO.Compression;
using System.Text;

namespace C3dMcpBridge;

/// <summary>
/// etransmit (0.31): the drawing and the files it needs in one .zip, like AutoCAD's eTransmit with "put all files in one
/// folder": the drawing (as it is open, unsaved changes included), its external references (nested ones too), raster
/// images, PDF / DWF / DGN underlays, SHX fonts, plot style tables and plotter configurations. Every DWG in the package is
/// re-pathed to the bare file names, so the package opens on another PC without broken references. No dialog and no
/// command line: the package is built through the API after the batch commits. A transmittal.txt in the zip lists every
/// file and every reference that could not be found. Civil 3D data shortcut references: the source drawings named in the current data shortcut
/// project are packed as they are (include_shortcut_sources).
/// </summary>
internal static class TransmitOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["etransmit"] = Etransmit;
    }

    private sealed class Options
    {
        public bool Fonts = true, PlotFiles = true;
        public DwgVersion Version = DwgVersion.Current;
    }

    private static object Etransmit(EditContext c, JsonElement p)
    {
        const string op = "etransmit";
        string target = NeedFullPath(p, "path", op, write: true);
        if (!SameName(Path.GetExtension(target), ".zip")) throw new ArgumentException($"{op}: path must end in .zip.");
        DocumentOps.CheckWritable(p, op, target);
        var opt = new Options
        {
            Fonts = BoolParam(p, "include_fonts") ?? true,
            PlotFiles = BoolParam(p, "include_plot_files") ?? true,
            Version = DocumentOps.VersionParam(p, op, dxf: false),
        };
        string docName = c.Doc.Name;
        string host = c.Doc.IsNamedDrawing ? Path.GetDirectoryName(docName) ?? "" : "";

        // A preview of the first level now (it is what the receipt shows); the package itself follows the commit.
        var preview = new Package(c.Db, opt, preview: true);
        preview.Scan(c.Db, c.Tr, host, repath: false);
        // Data shortcut references: their source drawings are found through the current data shortcut project and
        // packed as they are (the receiver repairs the references to them: Data Shortcuts > Repair Broken References).
        var refs = ReferenceNames(c);
        var sources = new List<string>();
        if (refs.Count > 0)
        {
            bool packSources = BoolParam(p, "include_shortcut_sources") ?? true;
            string? reason = "include_shortcut_sources is false";
            var published = new List<(string Name, string File)>();
            if (packSources)
            {
                published = ShortcutSources(out string? why);
                reason = published.Count == 0 ? why ?? "the current data shortcut project lists no published items" : null;
            }
            var unresolved = new List<string>();
            foreach (var r in refs)
            {
                var hit = published.FirstOrDefault(x => SameName(x.Name, r));
                if (hit.File != null && File.Exists(hit.File)) { if (!sources.Contains(hit.File, StringComparer.OrdinalIgnoreCase)) sources.Add(hit.File); }
                else unresolved.Add(r);
            }
            foreach (var src in sources) preview.AddFile(src, "shortcut source");
            if (unresolved.Count > 0)
            {
                foreach (var u in unresolved) preview.Note($"data shortcut source of {u}");
                c.Warn($"{op}: the source drawing of {unresolved.Count} data shortcut reference(s) ({string.Join(", ", unresolved.Take(8))}) was not found"
                       + (reason != null ? $" ({reason})" : " in the current data shortcut project") + "; set the data shortcut project folder, or promote them first.");
            }
            if (sources.Count > 0)
                c.Warn($"{op}: {sources.Count} data shortcut source drawing(s) are packed as they are; on the receiving PC repair the references to them (Data Shortcuts > Repair Broken References) or promote them before sending.");
        }
        if (preview.Missing.Count > 0)
            c.Warn($"{op}: {preview.Missing.Count} referenced file(s) were not found and will be listed as missing in transmittal.txt.");

        var db = c.Db;
        string mainName = (c.Doc.IsNamedDrawing ? Path.GetFileNameWithoutExtension(docName) : "Drawing") + ".dwg";
        c.AfterCommit.Add(() =>
        {
            var pack = new Package(db, opt, preview: false);
            foreach (var src in sources) pack.AddFile(src, "shortcut source");
            var report = pack.Build(mainName, host, target, docName);
            Audit.Write(op, new { target, files = report.Files, missing = report.Missing });
        });
        return new
        {
            queued = true, path = target,
            files = preview.Files.Select(f => new { file = f.Name, kind = f.Kind, source = f.Source }).ToList(),
            missing = preview.Missing,
            note = "The package is built after the batch is committed. Nested references of xrefs are added then and listed in transmittal.txt inside the zip.",
        };
    }

    /// <summary>Names of the alignments, profiles, surfaces and pipe networks that are data shortcut references.</summary>
    private static List<string> ReferenceNames(EditContext c)
    {
        var names = new List<string>();
        void Add(ObjectId id)
        {
            try { if (c.Tr.GetObject(id, OpenMode.ForRead) is CivilDb.Entity e && e.IsReferenceObject && !names.Contains(e.Name)) names.Add(e.Name); }
            catch { /* a release without the flag, or an object that cannot be opened */ }
        }
        try
        {
            foreach (ObjectId id in AllAlignmentIds(c.Civ, c.Tr))
            {
                Add(id);
                try { if (c.Tr.GetObject(id, OpenMode.ForRead) is CivilDb.Alignment a) foreach (ObjectId pid in a.GetProfileIds()) Add(pid); } catch { }
            }
            foreach (ObjectId id in c.Civ.GetSurfaceIds()) Add(id);
            foreach (ObjectId id in c.Civ.GetPipeNetworkIds()) Add(id);
        }
        catch { /* no Civil 3D content */ }
        return names;
    }

    /// <summary>
    /// The published items of the current data shortcut project with their source drawing, read through
    /// Autodesk.Civil.DataShortcuts by name (DataShortcutManager's members differ between releases). Empty, with the
    /// reason in why, when there is no project or the API is missing.
    /// </summary>
    private static List<(string Name, string File)> ShortcutSources(out string? why)
    {
        var list = new List<(string, string)>();
        why = null;
        try
        {
            var asm = typeof(CivilDb.Entity).Assembly;
            var ds = asm.GetType("Autodesk.Civil.DataShortcuts.DataShortcuts");
            var create = ds?.GetMethod("CreateDataShortcutManager", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (create == null) { why = "this release has no DataShortcuts API"; return list; }
            var args = new object?[create.GetParameters().Length];
            for (int i = 0; i < args.Length; i++) args[i] = false;
            var mgr = create.Invoke(null, args);
            if (mgr == null || (args.Length > 0 && args[0] is false)) { why = "no data shortcut project is set as the working project"; return list; }
            try
            {
                var t = mgr.GetType();
                int n = Convert.ToInt32(t.GetMethod("GetPublishedItemsCount")?.Invoke(mgr, null) ?? 0);
                var at = t.GetMethod("GetPublishedItemAt");
                for (int i = 0; i < n && at != null; i++)
                {
                    var item = at.Invoke(mgr, new object[] { i });
                    if (item == null) continue;
                    string? Prop(string prop) => item.GetType().GetProperty(prop)?.GetValue(item) as string;
                    string name = Prop("Name") ?? "";
                    string file = Prop("SourceFileName") ?? "", folder = Prop("SourceLocation") ?? "";
                    if (file.Length == 0) continue;
                    if (!Path.IsPathRooted(file) && folder.Length > 0) file = Path.Combine(folder, file);
                    list.Add((name, file));
                }
            }
            finally { (mgr as IDisposable)?.Dispose(); }
        }
        catch (System.Reflection.TargetInvocationException ex) { why = "data shortcut project: " + (ex.InnerException?.Message ?? ex.Message); }
        catch (Exception ex) { why = "data shortcut project: " + ex.Message; }
        return list;
    }

    internal sealed record Entry(string Name, string Kind, string Source);

    /// <summary>Builds the package: one flat folder, every DWG re-pathed to bare names, zipped at the end.</summary>
    private sealed class Package
    {
        private readonly Database _db;
        private readonly Options _opt;
        private readonly bool _preview;
        private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);    // source -> name in the package
        private readonly HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<string> _drawings = new();
        public List<Entry> Files { get; } = new();
        public List<string> Missing { get; } = new();

        public Package(Database db, Options opt, bool preview) { _db = db; _opt = opt; _preview = preview; }

        private string Reserve(string source, string kind)
        {
            if (_names.TryGetValue(source, out var known)) return known;
            string name = Path.GetFileName(source), stem = Path.GetFileNameWithoutExtension(source), ext = Path.GetExtension(source);
            for (int k = 2; !_used.Add(name); k++) name = $"{stem}_{k}{ext}";
            _names[source] = name;
            Files.Add(new Entry(name, kind, source));
            if (kind == "xref") _drawings.Enqueue(source);
            return name;
        }

        private void Miss(string what) { if (!Missing.Contains(what)) Missing.Add(what); }

        /// <summary>A file packed as it is (not re-pathed), e.g. a data shortcut source drawing.</summary>
        public void AddFile(string source, string kind) => Reserve(source, kind);

        /// <summary>Listed as missing in the receipt and transmittal.txt.</summary>
        public void Note(string missing) => Miss(missing);

        /// <summary>The file a stored path points at, looked for the way AutoCAD does: as stored, beside the host
        /// drawing, then on the support paths.</summary>
        private static string? Resolve(string? stored, string hostFolder, Database db, FindFileHint hint, string? active = null)
        {
            var tries = new List<string>();
            if (!string.IsNullOrWhiteSpace(active)) tries.Add(active!);
            if (string.IsNullOrWhiteSpace(stored)) return tries.FirstOrDefault(File.Exists);
            string s = stored!.Trim();
            try
            {
                if (Path.IsPathRooted(s)) tries.Add(s);
                if (hostFolder.Length > 0)
                {
                    if (!Path.IsPathRooted(s)) tries.Add(Path.GetFullPath(Path.Combine(hostFolder, s)));
                    tries.Add(Path.Combine(hostFolder, Path.GetFileName(s)));
                }
            }
            catch (ArgumentException) { /* an invalid stored path: support paths only */ }
            foreach (var t in tries) if (File.Exists(t)) return Path.GetFullPath(t);
            // the support paths: with the given hint, then as a plain support file (shape files such as ltypeshp.shx sit in
            // Support, not Fonts), against this database and then the drawing's own (a side copy may not resolve)
            foreach (var h in hint == FindFileHint.Default ? new[] { hint } : new[] { hint, FindFileHint.Default })
                foreach (var where in new[] { db, HostApplicationServices.WorkingDatabase })
                {
                    try
                    {
                        string found = HostApplicationServices.Current.FindFile(Path.GetFileName(s), where, h);
                        if (!string.IsNullOrEmpty(found) && File.Exists(found)) return Path.GetFullPath(found);
                    }
                    catch (Autodesk.AutoCAD.Runtime.Exception) { /* not found */ }
                }
            return null;
        }

        /// <summary>Find what a drawing refers to; with repath the references are rewritten to the package names.</summary>
        public void Scan(Database d, Transaction tr, string hostFolder, bool repath)
        {
            // external references (first level of this drawing; nested ones are scanned when their file is packed)
            var bt = (BlockTable)tr.GetObject(d.BlockTableId, OpenMode.ForRead);
            foreach (ObjectId id in bt)
            {
                var b = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (!b.IsFromExternalReference || b.IsDependent) continue;
                string? active = null;
                try { active = b.GetXrefDatabase(false)?.Filename; } catch { /* unloaded; never dispose: the host owns it */ }
                var src = Resolve(b.PathName, hostFolder, d, FindFileHint.XRefDrawing, active);
                if (src == null) { Miss($"xref {b.Name}: {b.PathName}"); continue; }
                string name = Reserve(src, "xref");
                if (repath) { b.UpgradeOpen(); b.PathName = name; }
            }
            // raster images
            var imageDict = RasterImageDef.GetImageDictionary(d);
            if (!imageDict.IsNull)
                foreach (DBDictionaryEntry e in (DBDictionary)tr.GetObject(imageDict, OpenMode.ForRead))
                {
                    if (tr.GetObject(e.Value, OpenMode.ForRead) is not RasterImageDef def) continue;
                    string? active = null;
                    try { active = def.ActiveFileName; } catch { }
                    var src = Resolve(def.SourceFileName, hostFolder, d, FindFileHint.Default, active);
                    if (src == null) { Miss($"image {e.Key}: {def.SourceFileName}"); continue; }
                    string name = Reserve(src, "image");
                    if (repath) { def.UpgradeOpen(); def.SourceFileName = name; }
                }
            // PDF, DWF and DGN underlays
            var nod = (DBDictionary)tr.GetObject(d.NamedObjectsDictionaryId, OpenMode.ForRead);
            foreach (var type in new[] { typeof(PdfDefinition), typeof(DwfDefinition), typeof(DgnDefinition) })
            {
                string key = UnderlayDefinition.GetDictionaryKey(type);
                if (!nod.Contains(key)) continue;
                foreach (DBDictionaryEntry e in (DBDictionary)tr.GetObject(nod.GetAt(key), OpenMode.ForRead))
                {
                    if (tr.GetObject(e.Value, OpenMode.ForRead) is not UnderlayDefinition def) continue;
                    var src = Resolve(def.SourceFileName, hostFolder, d, FindFileHint.UnderlayFile);
                    if (src == null) { Miss($"underlay {e.Key}: {def.SourceFileName}"); continue; }
                    string name = Reserve(src, "underlay");
                    if (repath) { def.UpgradeOpen(); def.SourceFileName = name; }
                }
            }
            // SHX fonts and shape files (TrueType fonts are Windows fonts and are not packed); found beside the drawing
            if (_opt.Fonts)
            {
                var ts = (TextStyleTable)tr.GetObject(d.TextStyleTableId, OpenMode.ForRead);
                foreach (ObjectId id in ts)
                {
                    var r = (TextStyleTableRecord)tr.GetObject(id, OpenMode.ForRead);
                    foreach (var font in new[] { r.FileName, r.BigFontFileName })
                    {
                        if (string.IsNullOrWhiteSpace(font)) continue;
                        string f = Path.HasExtension(font) ? font : font + ".shx";
                        if (!SameName(Path.GetExtension(f), ".shx")) continue;
                        var src = Resolve(f, hostFolder, d, r.IsShapeFile ? FindFileHint.CompiledShapeFile : FindFileHint.FontFile);
                        if (src == null) Miss($"font {f}"); else Reserve(src, "font");
                    }
                }
            }
            // plot style tables and plotter configurations of the layouts
            if (_opt.PlotFiles)
            {
                string roam = "";
                try { roam = Convert.ToString(CoreApp.GetSystemVariable("ROAMABLEROOTPREFIX")) ?? ""; } catch { }
                foreach (DBDictionaryEntry e in (DBDictionary)tr.GetObject(d.LayoutDictionaryId, OpenMode.ForRead))
                {
                    var l = (Layout)tr.GetObject(e.Value, OpenMode.ForRead);
                    string style = l.CurrentStyleSheet ?? "", device = l.PlotConfigurationName ?? "";
                    if (style.Length > 0)
                    {
                        var src = Resolve(style, roam.Length > 0 ? Path.Combine(roam, "Plotters", "Plot Styles") : hostFolder, d, FindFileHint.Default);
                        if (src == null) Miss($"plot style {style}"); else Reserve(src, "plot style");
                    }
                    if (device.Length > 0 && SameName(Path.GetExtension(device), ".pc3"))
                    {
                        var src = Resolve(device, roam.Length > 0 ? Path.Combine(roam, "Plotters") : hostFolder, d, FindFileHint.Default);
                        if (src == null) Miss($"plotter {device}"); else Reserve(src, "plotter");
                    }
                }
            }
        }

        public (int Files, int Missing) Build(string mainName, string hostFolder, string target, string docName)
        {
            if (_preview) throw new InvalidOperationException("a preview cannot be built");
            string work = Path.Combine(Path.GetTempPath(), "C3dMcpBridge", "etransmit_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                _used.Add(mainName);
                Files.Add(new Entry(mainName, "drawing", docName));
                // 1. the open drawing, as it is now, re-pathed
                using (var clone = _db.Wblock())
                {
                    using (var tr = clone.TransactionManager.StartTransaction())
                    {
                        Scan(clone, tr, hostFolder, repath: true);
                        tr.Commit();
                    }
                    clone.SaveAs(Path.Combine(work, mainName), _opt.Version);
                }
                // 2. every external reference, nested ones too, re-pathed in its own copy
                var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                while (_drawings.Count > 0)
                {
                    string src = _drawings.Dequeue();
                    if (!done.Add(src)) continue;
                    using var side = new Database(false, true);
                    side.ReadDwgFile(src, FileOpenMode.OpenForReadAndAllShare, true, "");
                    side.CloseInput(true);
                    using (var tr = side.TransactionManager.StartTransaction())
                    {
                        Scan(side, tr, Path.GetDirectoryName(src) ?? "", repath: true);
                        tr.Commit();
                    }
                    side.SaveAs(Path.Combine(work, _names[src]), _opt.Version);
                }
                // 3. the other files as they are
                foreach (var f in Files.Where(f => f.Kind != "drawing" && f.Kind != "xref"))
                    File.Copy(f.Source, Path.Combine(work, f.Name), true);
                // 4. the transmittal report
                var txt = new StringBuilder();
                txt.AppendLine($"Transmittal of {docName}");
                txt.AppendLine($"Created {DateTime.Now:yyyy-MM-dd HH:mm} by the Civil 3D MCP (etransmit). All files are in one folder; references point to these names.");
                txt.AppendLine();
                txt.AppendLine("Files:");
                foreach (var f in Files) txt.AppendLine($"  {f.Name}  [{f.Kind}]  from {f.Source}");
                txt.AppendLine();
                txt.AppendLine(Missing.Count == 0 ? "Missing: none" : "Missing (not found, not packed):");
                foreach (var m in Missing) txt.AppendLine("  " + m);
                File.WriteAllText(Path.Combine(work, "transmittal.txt"), txt.ToString(), new UTF8Encoding(true));
                // 5. the zip
                // Built next to the target and moved over it in one step: a failed zip no longer costs the previous one.
                string partial = target + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".partial";
                try
                {
                    ZipFile.CreateFromDirectory(work, partial, CompressionLevel.Optimal, false);
                    File.Move(partial, target, overwrite: true);
                }
                finally
                {
                    try { if (File.Exists(partial)) File.Delete(partial); } catch { /* best effort */ }
                }
                return (Files.Count, Missing.Count);
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { /* temp folder */ }
            }
        }
    }
}
