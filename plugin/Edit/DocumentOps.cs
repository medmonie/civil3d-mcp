using Autodesk.AutoCAD.PlottingServices;
using AcDb = Autodesk.AutoCAD.DatabaseServices;

namespace C3dMcpBridge;

/// <summary>
/// The drawing as a file: layouts, external references, saving / exporting, plotting to PDF. Saving and plotting
/// cannot happen inside the batch transaction, so they are queued and run right after the commit.
/// </summary>
internal static class DocumentOps
{
    private const string PdfPlotter = "DWG To PDF.pc3";

    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["layout_create"] = LayoutCreate;
        ops["xref_attach"] = XrefAttach;
        ops["drawing_save"] = DrawingSave;
        ops["plot_pdf"] = PlotPdf;
    }

    // ---------------------------------------------------------------- file paths

    /// <summary>The 'path' parameter as a full path with one of the given extensions.</summary>
    private static string FullPath(JsonElement p, string op, bool write, params string[] extensions)
    {
        string path = NeedStr(p, "path");
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException($"{op}: path must be a full path such as C:\\Projects\\file{extensions[0]}.");
        if (!extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException($"{op}: the file must end in {string.Join(" or ", extensions)}.");
        return write ? FilePolicy.Write(path, op) : FilePolicy.Read(path, op);
    }

    /// <summary>A file about to be written: its folder must exist, and an existing file needs overwrite: true.</summary>
    internal static void CheckWritable(JsonElement p, string op, string target)
    {
        if (!Directory.Exists(Path.GetDirectoryName(target))) throw new ArgumentException($"{op}: folder not found: {Path.GetDirectoryName(target)}");
        if (File.Exists(target) && !(BoolParam(p, "overwrite") ?? false))
            throw new ArgumentException($"{op}: {target} already exists (pass overwrite: true to replace it).");
    }

    // ---------------------------------------------------------------- layouts and xrefs

    private static object LayoutCreate(EditContext c, JsonElement p)
    {
        string name = NeedStr(p, "name");
        var lm = LayoutManager.Current;
        if (lm.LayoutExists(name)) throw new ArgumentException($"Layout '{name}' already exists.");
        CheckSymbolName(name, "layout");
        return new { layout = name, handle = H(SheetOps.CreateLayout(c, name).ObjectId) };
    }

    private static object XrefAttach(EditContext c, JsonElement p)
    {
        string path = FullPath(p, "xref_attach", false, ".dwg");
        if (!File.Exists(path)) throw new ArgumentException($"xref_attach: file not found: {path}");
        string name = StrParam(p, "name") ?? Path.GetFileNameWithoutExtension(path);
        var bt = (BlockTable)c.Tr.GetObject(c.Db.BlockTableId, OpenMode.ForRead);
        if (bt.Has(name)) throw new ArgumentException($"A block or xref named '{name}' already exists.");
        bool overlay = BoolParam(p, "overlay") ?? false;
        // A drawing with Civil 3D objects: Database.AttachXref runs, but Civil 3D then refuses the batch's commit with
        // eNotCurrentDatabase (live runs 1-6 of 0.31 on 2027; a plain AutoCAD DWG attaches through the API). Such a file
        // is attached with Civil 3D's own -XREF command after the commit instead, which loads it the way the user would.
        if (HasCivilObjects(path))
            return XrefAttachByCommand(c, p, path, name, overlay);
        // Attaching reads the xref into a side database; Civil 3D can leave that as the working database, and the batch's
        // commit then fails with eNotCurrentDatabase (live run 3 of 0.31). The drawing is made working before and after.
        if (HostApplicationServices.WorkingDatabase != c.Db) HostApplicationServices.WorkingDatabase = c.Db;
        ObjectId xrefId;
        try { xrefId = overlay ? c.Db.OverlayXref(path, name) : c.Db.AttachXref(path, name); }
        finally { if (HostApplicationServices.WorkingDatabase != c.Db) HostApplicationServices.WorkingDatabase = c.Db; }
        if (xrefId.IsNull) throw new InvalidOperationException("Civil 3D could not attach the file.");
        var br = new BlockReference(OptPt(p, "at", "xref_attach") ?? Point3d.Origin, xrefId);
        if (DblParam(p, "rotation_deg") is double rot) br.Rotation = Rad(rot);
        if (PositiveParam(p, "scale") is double sc) br.ScaleFactors = new Scale3d(sc);
        return new { xref = name, path, type = overlay ? "overlay" : "attach", handle = H(c.Append(br, p)) };
    }

    /// <summary>Whether a drawing's model space holds Civil 3D objects (DXF names starting AECC), read without opening it.</summary>
    private static bool HasCivilObjects(string path)
    {
        try
        {
            using var side = new Database(false, true);
            side.ReadDwgFile(path, FileOpenMode.OpenForReadAndAllShare, true, "");
            using var tr = side.TransactionManager.StartTransaction();
            int n = 0;
            foreach (ObjectId id in ModelSpace(side, tr))
            {
                if (id.ObjectClass.DxfName.StartsWith("AECC", StringComparison.OrdinalIgnoreCase)) return true;
                if (++n > 200000) break;
            }
            return false;
        }
        catch (Autodesk.AutoCAD.Runtime.Exception) { return false; }   // unreadable here: the API attach reports it
    }

    /// <summary>xref_attach of a Civil 3D drawing: -XREF on the command line after the commit (current space and layer).</summary>
    private static object XrefAttachByCommand(EditContext c, JsonElement p, string path, string name, bool overlay)
    {
        const string op = "xref_attach";
        if (path.Any(ch => ch == '"' || ch == ';' || char.IsControl(ch)))
            throw new ArgumentException($"{op}: the path cannot contain quotes, semicolons or control characters (a Civil 3D drawing is attached on the command line).");
        string stem = Path.GetFileNameWithoutExtension(path);
        var bt = (BlockTable)c.Tr.GetObject(c.Db.BlockTableId, OpenMode.ForRead);
        if (bt.Has(stem)) throw new ArgumentException($"{op}: a block or xref named '{stem}' already exists (a Civil 3D drawing is attached under its file name).");
        if (!SameName(name, stem)) c.Warn($"{op}: a drawing with Civil 3D objects is attached with -XREF, which names it after the file: '{stem}', not '{name}'.");
        if (Has(p, "layer") || Has(p, "layout"))
            c.Warn($"{op}: -XREF places it in the current space on the current layer; layer / layout are not applied (move it after with entity_set).");
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var at = OptPt(p, "at", op) ?? Point3d.Origin;
        double scale = PositiveParam(p, "scale") ?? 1.0, rot = DblParam(p, "rotation_deg") ?? 0.0;
        string file = path.Contains(' ') ? "\"" + path + "\"" : path;
        // With FILEDIA 1, -XREF Attach opens the Select Reference File dialog instead of reading the path (live run 7), so
        // FILEDIA is 0 for the command and put back after it (also when the attach is cancelled or fails).
        object filedia = 1;
        try { filedia = CoreApp.GetSystemVariable("FILEDIA"); } catch { }
        string orig = Convert.ToString(filedia, inv) ?? "1";
        bool change = orig != "0";
        string script = (change ? "_.FILEDIA\n0\n" : "")
                      + "_.-XREF\n" + (overlay ? "_O\n" : "_A\n") + file + "\n"
                      + $"{at.X.ToString("R", inv)},{at.Y.ToString("R", inv)},{at.Z.ToString("R", inv)}\n"
                      + $"{scale.ToString("R", inv)}\n{scale.ToString("R", inv)}\n{rot.ToString("R", inv)}\n"
                      + (change ? "_.FILEDIA\n" + orig + "\n" : "");
        if (change) ExportExtraOps.RestoreAfter(c, "-XREF|XREF|XATTACH", "FILEDIA", filedia);
        var doc = c.Doc;
        c.AfterCommit.Add(() =>
        {
            Audit.Write(op, new { path, name = stem, overlay, by = "-XREF" });
            doc.SendStringToExecute(script, true, false, true);
        });
        return new
        {
            xref = stem, path, type = overlay ? "overlay" : "attach", queued = true, by = "-XREF command",
            note = "The file has Civil 3D objects, so it is attached with Civil 3D's -XREF command after this batch commits (it finishes after the reply; check with list_xrefs).",
        };
    }

    // ---------------------------------------------------------------- save / export

    /// <summary>The release names a client may give for 'version', and the DwgVersion each stands for. Looked up by
    /// name at run time (Enum.Parse) so a member missing from one release's API is an error message, not a build break.
    /// R12 is a DXF-only format.</summary>
    internal static readonly (string Name, string Enum)[] Versions =
    {
        ("r12", "AC1009"), ("2000", "AC1015"), ("2004", "AC1800"), ("2007", "AC1021"), ("2010", "AC1024"),
        ("2013", "AC1027"), ("2018", "AC1032"),
    };

    /// <summary>The 'version' parameter as a DwgVersion (Current when absent).</summary>
    internal static DwgVersion VersionParam(JsonElement p, string op, bool dxf)
    {
        string? v = StrParam(p, "version");
        if (v == null || SameName(v, "current")) return DwgVersion.Current;
        var hit = Versions.FirstOrDefault(x => SameName(x.Name, v.Trim()));
        if (hit.Name == null) throw new ArgumentException($"{op}: version must be one of current, {string.Join(", ", Versions.Select(x => x.Name))}.");
        if (hit.Name == "r12" && !dxf) throw new ArgumentException($"{op}: R12 is available for DXF only.");
        try { return (DwgVersion)Enum.Parse(typeof(DwgVersion), hit.Enum); }
        catch (ArgumentException) { throw new ArgumentException($"{op}: this Civil 3D release cannot write version {hit.Name}."); }
    }

    /// <summary>Verified live: Database.SaveAs to a new path renames the OPEN drawing (it is "Save As"), so a true
    /// copy is written from a Wblock clone instead. 'handles' writes only those objects (Wblock of a selection) to a
    /// new DWG / DXF; 'version' writes an older release (AutoCAD 2000 to 2018, R12 for DXF).</summary>
    private static object DrawingSave(EditContext c, JsonElement p)
    {
        const string op = "drawing_save";
        string format = Choice(p, "format", "dwg", "dwg", "dxf");
        bool copy = BoolParam(p, "copy") ?? false;
        bool dxf = format == "dxf";
        var version = VersionParam(p, op, dxf);
        int precision = IntParam(p, "precision", 16, 0, 16);
        bool selection = Has(p, "handles");
        string target = Has(p, "path") ? FullPath(p, op, true, "." + format) : c.Doc.Name;
        bool inPlace = SameName(target, c.Doc.Name);

        string mode;
        if (inPlace)
        {
            if (dxf || copy || selection) throw new ArgumentException($"{op}: give a different path for a copy, a selection or a DXF export.");
            if (version != DwgVersion.Current) throw new ArgumentException($"{op}: an older version is written as a copy; give a path (and copy: true, or format dxf).");
            if (!c.Doc.IsNamedDrawing) throw new ArgumentException($"{op}: this drawing has never been saved; give a path.");
            mode = "save";
        }
        else
        {
            CheckWritable(p, op, target);
            mode = selection ? (dxf ? "dxf selection" : "dwg selection") : dxf ? "dxf export" : copy ? "copy" : "save as";
        }
        if (!dxf && Has(p, "precision")) throw new ArgumentException($"{op}: precision applies to DXF only.");
        if (version != DwgVersion.Current && version != DwgVersion.Newest)
            c.Warn($"{op}: Civil 3D objects written in an older version are kept as proxy objects (shown, not editable) in that release.");

        // A selection: model-space objects by handle, checked now so a wrong handle fails the batch before anything runs.
        var ids = new ObjectIdCollection();
        Point3d basePoint = OptPt(p, "base_point", op) ?? Point3d.Origin;
        if (selection)
        {
            var ms = SymbolUtilityServices.GetBlockModelSpaceId(c.Db);
            foreach (var h in StrList(p, "handles", 100000))
            {
                var id = IdFromHandle(c.Db, h);
                if (id.IsErased) throw new ArgumentException($"{op}: object {h} is erased.");
                if (c.Tr.GetObject(id, OpenMode.ForRead) is not Entity e) throw new ArgumentException($"{op}: {h} is not a drawing entity.");
                if (e.OwnerId != ms) throw new ArgumentException($"{op}: {h} is not in model space; only model-space objects can be written as a selection.");
                if (!ids.Contains(id)) ids.Add(id);
            }
        }
        else if (Has(p, "base_point")) throw new ArgumentException($"{op}: base_point applies with handles only.");

        var db = c.Db;
        c.AfterCommit.Add(() =>
        {
            switch (mode)
            {
                case "dxf export": db.DxfOut(target, precision, version); break;
                case "copy":
                    using (var clone = db.Wblock()) clone.SaveAs(target, version);
                    break;
                case "dwg selection":
                case "dxf selection":
                    using (var part = db.Wblock(ids, basePoint))
                    {
                        if (mode == "dxf selection") part.DxfOut(target, precision, version);
                        else part.SaveAs(target, version);
                    }
                    break;
                default: db.SaveAs(target, true, version, db.SecurityParameters); break;
            }
            Audit.Write(op, new { mode, target, version = version.ToString(), objects = ids.Count });
        });
        return new
        {
            queued = true, mode, target, version = StrParam(p, "version") ?? "current",
            objects = selection ? ids.Count : (int?)null,
            note = mode switch
            {
                "save" => "The drawing is saved in place after the batch is committed.",
                "save as" => "After the batch is committed the OPEN drawing is saved under this new name and continues as that file (like Save As).",
                "copy" => "A copy is written after the batch is committed; the open drawing keeps its own name.",
                "dwg selection" or "dxf selection" => "Only the given objects (with the layers, blocks and styles they use) are written after the batch is committed, like WBLOCK.",
                _ => "A DXF is written after the batch is committed; the open drawing keeps its own name.",
            },
        };
    }

    // ---------------------------------------------------------------- plot to PDF

    /// <summary>
    /// One layout to one PDF (path, layout?), several layouts to one multi-sheet PDF (path + layouts), or one PDF per
    /// layout (folder + layouts). 'layouts' is a list of names or "all" (every paper-space layout in tab order).
    /// </summary>
    private static object PlotPdf(EditContext c, JsonElement p)
    {
        string? paper = StrParam(p, "paper");
        string? plotStyle = StrParam(p, "plot_style");
        var doc = c.Doc;
        void WarnScale(IEnumerable<string?> names)
        {
            if (paper == null) return;
            foreach (var n in names)
            {
                var l = n == null ? null : FindLayout(c.Db, c.Tr, n);
                if (l == null || l.ModelType) continue;
                bool fit = l.UseStandardScale && l.StdScaleType == StdScaleType.ScaleToFit;
                if (!fit && !l.CanonicalMediaName.Contains(paper, StringComparison.OrdinalIgnoreCase))
                    c.Warn($"plot_pdf: '{l.LayoutName}' is laid out on {l.CanonicalMediaName} at its own scale; on '{paper}' it is not " +
                           "scaled. For a smaller sheet run page_setup_set scale: \"fit\" on it first.");
            }
        }
        List<string>? layouts = null;
        if (Has(p, "layouts"))
        {
            var v = p.GetProperty("layouts");
            layouts = v.ValueKind == JsonValueKind.String && SameName(v.GetString(), "all")
                ? PaperLayouts(c.Db, c.Tr).Select(l => l.LayoutName).ToList()
                : StrList(p, "layouts", 500).Select(n => FindLayout(c.Db, c.Tr, n).LayoutName).ToList();
            if (layouts.Count == 0) throw new ArgumentException("plot_pdf: no layouts to plot.");
        }

        if (StrParam(p, "folder") is string folder)
        {
            if (layouts == null) throw new ArgumentException("plot_pdf: 'folder' plots one PDF per layout; give layouts (a list or \"all\").");
            if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder)) throw new ArgumentException($"plot_pdf: folder not found: {folder}");
            string stem = Path.GetFileNameWithoutExtension(doc.Name);
            var files = new List<string>();
            foreach (var l in layouts)
            {
                string file = FilePolicy.Write(Path.Combine(folder, $"{stem} - {FileSafe(l)}.pdf"), "plot_pdf");
                if (File.Exists(file) && !(BoolParam(p, "overwrite") ?? false))
                    throw new ArgumentException($"plot_pdf: {file} already exists (pass overwrite: true to replace it).");
                files.Add(file);
            }
            WarnScale(layouts);
            c.AfterCommit.Add(() => { for (int i = 0; i < layouts.Count; i++) Plot(doc, new List<string?> { layouts[i] }, files[i], paper, plotStyle); });
            return new { queued = true, files, layouts, note = $"One PDF per layout with '{PdfPlotter}', after the batch is committed." };
        }

        string target = FullPath(p, "plot_pdf", true, ".pdf");
        CheckWritable(p, "plot_pdf", target);
        if (layouts == null)
        {
            string? layout = StrParam(p, "layout");
            if (layout != null) { layout = FindLayout(c.Db, c.Tr, layout).LayoutName; WarnScale(new[] { layout }); }
            c.AfterCommit.Add(() => Plot(doc, new List<string?> { layout }, target, paper, plotStyle));
            return new
            {
                queued = true, target, layout = layout ?? "(current)",
                note = $"Plotted with '{PdfPlotter}' after the batch is committed. Model space is plotted to its extents, fitted; a layout is plotted as laid out.",
            };
        }
        // AutoCAD's plot engine puts only sheets of the same paper and orientation into one PDF; check before committing.
        var papers = layouts.Select(n => FindLayout(c.Db, c.Tr, n))
            .GroupBy(l => paper ?? $"{l.CanonicalMediaName} / {l.PlotRotation}").ToList();
        if (papers.Count > 1)
            throw new ArgumentException("plot_pdf: one multi-sheet PDF needs every layout on the same paper and orientation. These differ: " +
                string.Join("; ", papers.Select(g => $"{g.Key}: {string.Join(", ", g.Select(l => l.LayoutName))}")) +
                ". Give 'paper' for all of them, set them alike with page_setup_set, or use 'folder' for one PDF per layout.");
        WarnScale(layouts);
        var sheets = layouts.Cast<string?>().ToList();
        c.AfterCommit.Add(() => Plot(doc, sheets, target, paper, plotStyle));
        return new { queued = true, target, sheets = layouts, note = $"One multi-sheet PDF with '{PdfPlotter}', after the batch is committed; each layout uses its own page setup." };
    }

    private static string FileSafe(string name) => string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));

    /// <summary>The canonical name of the first paper size whose canonical or display name contains 'paper'.</summary>
    internal static string FindPaper(PlotSettingsValidator validator, PlotSettings settings, string paper)
    {
        foreach (string? canonical in validator.GetCanonicalMediaNameList(settings))
        {
            if (canonical == null) continue;
            string display = validator.GetLocaleMediaName(settings, canonical) ?? "";
            if (canonical.Contains(paper, StringComparison.OrdinalIgnoreCase) || display.Contains(paper, StringComparison.OrdinalIgnoreCase))
                return canonical;
        }
        throw new ArgumentException($"No paper size of '{settings.PlotConfigurationName}' matches '{paper}' (try e.g. 'A1', 'A3', 'ISO full bleed A1').");
    }

    /// <summary>The layout's own page setup, redirected to the PDF plotter (with the paper and plot style asked for).</summary>
    private static PlotSettings PdfSettings(Layout layout, string? paper, string? plotStyle)
    {
        var settings = new PlotSettings(layout.ModelType);
        settings.CopyFrom(layout);
        var validator = PlotSettingsValidator.Current;
        // Keep the layout's own paper: switching the device with no paper falls back to the device default (Letter).
        string media = layout.CanonicalMediaName;
        var size = layout.PlotPaperSize;
        validator.SetPlotConfigurationName(settings, PdfPlotter, null);
        validator.RefreshLists(settings);
        if (paper != null) validator.SetCanonicalMediaName(settings, FindPaper(validator, settings, paper));
        else if (!layout.ModelType)
        {
            bool known = false;
            foreach (string? m in validator.GetCanonicalMediaNameList(settings))
                if (string.Equals(m, media, StringComparison.OrdinalIgnoreCase)) { known = true; break; }
            if (known) validator.SetCanonicalMediaName(settings, media);
            else if (size.X > 0 && size.Y > 0) validator.SetClosestMediaName(settings, size.X, size.Y, PlotPaperUnit.Millimeters, true);
        }
        if (layout.ModelType)
        {
            validator.SetUseStandardScale(settings, true);
            validator.SetPlotType(settings, AcDb.PlotType.Extents);
            validator.SetStdScaleType(settings, StdScaleType.ScaleToFit);
            validator.SetPlotCentered(settings, true);
        }
        else
        {
            // Switching the device can reset the plot area and scale to the device defaults (roadmap #47: a layout set to
            // "fit" was plotted 1:1). Re-apply the layout's own plot type, scale, centring and rotation after the switch.
            try
            {
                if (layout.PlotType != AcDb.PlotType.Window && layout.PlotType != AcDb.PlotType.View)
                    validator.SetPlotType(settings, layout.PlotType);
                validator.SetPlotRotation(settings, layout.PlotRotation);
                if (layout.UseStandardScale)
                {
                    validator.SetUseStandardScale(settings, true);
                    validator.SetStdScaleType(settings, layout.StdScaleType);
                }
                else
                {
                    validator.SetUseStandardScale(settings, false);
                    validator.SetCustomPrintScale(settings, layout.CustomPrintScale);
                }
                validator.SetPlotCentered(settings, layout.PlotCentered);
            }
            catch (Exception) { /* keep what CopyFrom gave */ }
        }
        // a paper-space layout keeps its own plot area and scale (1:1 as laid out, or what page_setup_set chose)
        if (plotStyle != null) validator.SetCurrentStyleSheet(settings, plotStyle);
        return settings;
    }

    /// <summary>Plot the layouts (null = the current one) as the pages of one PDF, in the foreground.</summary>
    private static void Plot(Document doc, List<string?> layoutNames, string target, string? paper, string? plotStyle)
    {
        if (PlotFactory.ProcessPlotState != ProcessPlotState.NotPlotting)
            throw new InvalidOperationException("Another plot is in progress.");
        object? oldBackground = Sysvars.Set("BACKGROUNDPLOT", (short)0);   // plot in the foreground so the file exists when we return
        var lm = LayoutManager.Current;
        string original = lm.CurrentLayout;
        try
        {
            // a layout is plotted only while it is current; switch to the first one before the plot starts
            SheetOps.MakeCurrent(layoutNames[0] ?? original);
            using var tr = doc.Database.TransactionManager.StartTransaction();
            using var engine = PlotFactory.CreatePublishEngine();
            engine.BeginPlot(null, null);
            for (int i = 0; i < layoutNames.Count; i++)
            {
                string name = layoutNames[i] ?? original;
                SheetOps.MakeCurrent(name);
                var layout = (Layout)tr.GetObject(lm.GetLayoutId(name), OpenMode.ForRead);
                using var settings = PdfSettings(layout, paper, plotStyle);
                using var info = new PlotInfo { Layout = layout.ObjectId, OverrideSettings = settings };
                using var infoValidator = new PlotInfoValidator { MediaMatchingPolicy = MatchingPolicy.MatchEnabled };
                infoValidator.Validate(info);
                if (i == 0) engine.BeginDocument(info, doc.Name, null, 1, true, target);
                using var page = new PlotPageInfo();
                engine.BeginPage(page, info, i == layoutNames.Count - 1, null);
                engine.BeginGenerateGraphics(null);
                engine.EndGenerateGraphics(null);
                engine.EndPage(null);
            }
            engine.EndDocument(null);
            engine.EndPlot(null);
            tr.Commit();
        }
        finally
        {
            try { SheetOps.MakeCurrent(original); } catch { /* keep going */ }
            Sysvars.Restore("BACKGROUNDPLOT", oldBackground);
        }
    }
}
