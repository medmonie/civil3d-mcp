using Autodesk.AutoCAD.PlottingServices;

namespace C3dMcpBridge;

/// <summary>
/// publish_pdf (v0.27, roadmap #46): several layouts into ONE PDF even when their paper sizes differ (A0 and A1 sheets
/// together), through AutoCAD's Publish (a DSD sheet list run by Publisher.PublishExecute, no dialog). plot_pdf's plot
/// engine only puts sheets of one paper size into a PDF. Each sheet uses its layout's own page setup with the PDF
/// plotter. Runs after the batch commits; the drawing must have been saved once (Publish reads it by file name).
/// </summary>
internal static class PublishOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["publish_pdf"] = PublishPdf;
        ops["publish_dwf"] = PublishDwf;
    }

    private const string Plotter = "DWG To PDF.pc3";
    private const string DwfPlotter = "DWF6 ePlot.pc3";
    private const string DwfxPlotter = "DWFx ePlot (XPS Compatible).pc3";

    private static object PublishPdf(EditContext c, JsonElement p) => Queue(c, p, "publish_pdf", ".pdf", SheetType.MultiPdf, Plotter);

    /// <summary>publish_dwf (0.31): the same Publish into one multi-sheet DWF (.dwf) or DWFx (.dwfx), no dialog.</summary>
    private static object PublishDwf(EditContext c, JsonElement p)
    {
        string path = NeedStr(p, "path");
        bool dwfx = SameName(Path.GetExtension(path), ".dwfx");
        return Queue(c, p, "publish_dwf", dwfx ? ".dwfx" : ".dwf", dwfx ? SheetType.MultiDwfx : SheetType.MultiDwf, dwfx ? DwfxPlotter : DwfPlotter);
    }

    private static object Queue(EditContext c, JsonElement p, string op, string ext, SheetType sheetType, string plotter)
    {
        string target = NeedFullPath(p, "path", op, write: true);
        if (!SameName(Path.GetExtension(target), ext))
            throw new ArgumentException(op == "publish_dwf" ? $"{op}: path must end in .dwf or .dwfx." : $"{op}: path must end in {ext}.");
        if (!Directory.Exists(Path.GetDirectoryName(target))) throw new ArgumentException($"{op}: folder not found: {Path.GetDirectoryName(target)}");
        if (File.Exists(target) && !(BoolParam(p, "overwrite") ?? false)) throw new ArgumentException($"{op}: {target} already exists (pass overwrite: true).");
        if (!c.Doc.IsNamedDrawing) throw new ArgumentException($"{op}: save the drawing once first (Publish reads layouts from the saved drawing file); use drawing_save.");

        List<Layout> layouts;
        var v = p.TryGetProperty("layouts", out var lv) ? lv : default;
        if (v.ValueKind == JsonValueKind.Undefined || (v.ValueKind == JsonValueKind.String && SameName(v.GetString(), "all")))
            layouts = PaperLayouts(c.Db, c.Tr);
        else layouts = StrList(p, "layouts", 500).Select(n => FindLayout(c.Db, c.Tr, n)).ToList();
        if (layouts.Count == 0) throw new ArgumentException($"{op}: the drawing has no paper-space layouts to publish.");
        var sheets = layouts.Select(l => new { layout = l.LayoutName, paper = l.CanonicalMediaName }).ToList();
        string dwg = c.Doc.Name;
        bool modified = Convert.ToInt32(CoreApp.GetSystemVariable("DBMOD")) != 0;
        if (modified)
            c.Warn($"{op}: the drawing has unsaved changes and Publish reads it from disk: put drawing_save before this operation, or a new or changed layout is missing or out of date.");

        c.AfterCommit.Add(() => Publish(op, dwg, layouts.Select(l => l.LayoutName).ToList(), target, sheetType, plotter));
        return new
        {
            queued = true, target, sheets, sizes = sheets.Select(s => s.paper).Distinct().Count(),
            note = $"Published with '{plotter}' after the batch commits: one {ext.TrimStart('.').ToUpperInvariant()} file, one sheet per layout, each on its own paper size.",
        };
    }

    private static void Publish(string op, string dwg, List<string> layouts, string target, SheetType sheetType, string plotter)
    {
        if (PlotFactory.ProcessPlotState != ProcessPlotState.NotPlotting) throw new InvalidOperationException("Another plot or publish is in progress.");
        object oldBackground = CoreApp.GetSystemVariable("BACKGROUNDPLOT");
        CoreApp.SetSystemVariable("BACKGROUNDPLOT", (short)0);   // foreground: the PDF exists when this returns
        string work = Path.Combine(Path.GetTempPath(), "C3dMcpBridge");
        Directory.CreateDirectory(work);
        string dsdFile = Path.Combine(work, $"publish_{Guid.NewGuid():N}.dsd");
        try
        {
            using var entries = new DsdEntryCollection();
            foreach (var l in layouts)
                entries.Add(new DsdEntry
                {
                    DwgName = dwg, Layout = l, Title = Path.GetFileNameWithoutExtension(dwg) + "-" + l, Nps = "", NpsSourceDwg = "",
                });
            using var dsd = new DsdData();
            dsd.SetDsdEntryCollection(entries);
            dsd.SheetType = sheetType;
            dsd.IsSheetSet = true;
            dsd.IsHomogeneous = false;
            dsd.NoOfCopies = 1;
            dsd.DestinationName = target;
            dsd.ProjectPath = Path.GetDirectoryName(target) + Path.DirectorySeparatorChar;
            dsd.SheetSetName = "C3dMcp";
            dsd.PromptForDwfName = false;
            dsd.LogFilePath = Path.Combine(work, "publish.log");
            // Known Publish quirk: some flags are only honoured when read back from a DSD file.
            dsd.WriteDsd(dsdFile);
            string text = File.ReadAllText(dsdFile)
                .Replace("PromptForDwfName=TRUE", "PromptForDwfName=FALSE")
                .Replace("PromptForPwd=TRUE", "PromptForPwd=FALSE");
            File.WriteAllText(dsdFile, text);
            dsd.ReadDsd(dsdFile);
            var config = PlotConfigManager.SetCurrentConfig(plotter);
            CoreApp.Publisher.PublishExecute(dsd, config);
            Audit.Write(op, new { target, layouts });
            if (!File.Exists(target))
                throw new InvalidOperationException($"Publish finished but {target} was not written. Publish reads the drawing from disk: save it first " +
                    "(drawing_save in the same batch, before this operation), especially after creating or changing layouts.");
        }
        finally
        {
            try { File.Delete(dsdFile); } catch { }
            try { CoreApp.SetSystemVariable("BACKGROUNDPLOT", oldBackground); } catch { }
        }
    }
}
