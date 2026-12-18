using System.Text.RegularExpressions;
using Autodesk.AutoCAD.PlottingServices;

namespace C3dMcpBridge;

/// <summary>
/// Images of the drawing (0.31): view_snapshot (read) returns a PNG of a model-space area, of objects or of a layout so
/// the AI client can look at the drawing; plot_image (edit) writes a PNG / JPG file. Both plot through AutoCAD's own
/// raster plotters (PublishToWeb PNG.pc3 / PublishToWeb JPG.pc3) with the plot engine, in the foreground, no dialog: the
/// image is what a plot shows (white paper, the layout's plot style), not a screen grab, and the screen is not changed
/// except that the plotted layout is made current for the plot and switched back.
/// </summary>
internal static class ImageOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["plot_image"] = PlotImage;
    }

    internal const string PngPlotter = "PublishToWeb PNG.pc3";
    internal const string JpgPlotter = "PublishToWeb JPG.pc3";
    private const int MaxSnapshotBytes = 8 * 1024 * 1024;

    /// <summary>What to plot: a layout ("Model" or a paper layout) and, in model space, a window (null = extents).</summary>
    internal sealed record Area(string Layout, Extents2d? Window);

    /// <summary>The area from 'layout', 'window' [[x1,y1],[x2,y2]] or 'handles' (their extents plus 'margin').</summary>
    internal static Area AreaParam(Database db, Transaction tr, JsonElement p, string op)
    {
        string layout = StrParam(p, "layout") ?? "Model";
        if (!SameName(layout, "Model")) layout = FindLayout(db, tr, layout).LayoutName;
        bool model = SameName(layout, "Model");
        if (Has(p, "window") && Has(p, "handles")) throw new ArgumentException($"{op}: give window or handles, not both.");
        if (!model && (Has(p, "window") || Has(p, "handles"))) throw new ArgumentException($"{op}: window and handles are for model space; a layout is plotted whole.");
        if (Has(p, "window"))
        {
            var w = PtList(p, "window", $"{op} window", 2, 2);
            var e = new Extents2d(Math.Min(w[0].X, w[1].X), Math.Min(w[0].Y, w[1].Y), Math.Max(w[0].X, w[1].X), Math.Max(w[0].Y, w[1].Y));
            if (e.MaxPoint.X - e.MinPoint.X <= 0 || e.MaxPoint.Y - e.MinPoint.Y <= 0) throw new ArgumentException($"{op}: the window has no area.");
            return new Area("Model", e);
        }
        if (Has(p, "handles"))
        {
            double margin = DblParam(p, "margin") ?? 0.1;
            if (margin < 0 || margin > 5) throw new ArgumentException($"{op}: margin is a fraction of the size, 0 to 5 (default 0.1).");
            Extents3d? all = null;
            foreach (var h in StrList(p, "handles", 5000))
            {
                if (tr.GetObject(IdFromHandle(db, h), OpenMode.ForRead) is not Entity ent) throw new ArgumentException($"{op}: {h} is not a drawing object.");
                try { var x = ent.GeometricExtents; if (all is Extents3d a) { a.AddExtents(x); all = a; } else all = x; }
                catch { /* no extents */ }
            }
            if (all is not Extents3d ext) throw new ArgumentException($"{op}: none of the objects has extents to show.");
            double dx = Math.Max(ext.MaxPoint.X - ext.MinPoint.X, 1e-3), dy = Math.Max(ext.MaxPoint.Y - ext.MinPoint.Y, 1e-3);
            double m = Math.Max(dx, dy) * margin;
            return new Area("Model", new Extents2d(ext.MinPoint.X - m, ext.MinPoint.Y - m, ext.MaxPoint.X + m, ext.MaxPoint.Y + m));
        }
        return new Area(layout, null);
    }

    private static readonly Regex Pixels = new(@"(\d+(?:\.\d+)?)_?x_?(\d+(?:\.\d+)?)_?Pixels", RegexOptions.IgnoreCase);

    /// <summary>The raster plotter's paper closest to 'width' pixels wide (the smallest at least that wide, else the
    /// largest), turned to landscape or portrait like the area. Returns (canonical name, width, height).</summary>
    private static (string Name, int W, int H) Media(PlotSettingsValidator v, PlotSettings ps, int width, bool portrait)
    {
        var sizes = new List<(string Name, int W, int H)>();
        foreach (string name in v.GetCanonicalMediaNameList(ps))
        {
            var m = Pixels.Match(name);
            if (!m.Success) continue;
            int a = (int)double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            int b = (int)double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            sizes.Add((name, Math.Max(a, b), Math.Min(a, b)));
        }
        if (sizes.Count == 0) throw new InvalidOperationException("the raster plotter lists no pixel sizes.");
        var pick = sizes.Where(s => s.W >= width).OrderBy(s => s.W).ThenByDescending(s => s.H).FirstOrDefault();
        if (pick.Name == null) pick = sizes.OrderByDescending(s => s.W).First();
        return portrait ? (pick.Name, pick.H, pick.W) : pick;
    }

    /// <summary>Plot the area to an image file, in the foreground (the file exists when this returns).</summary>
    internal static (int W, int H) Plot(Document doc, Area area, string plotter, int width, string target)
    {
        if (PlotFactory.ProcessPlotState != ProcessPlotState.NotPlotting) throw new InvalidOperationException("Another plot is in progress.");
        object oldBackground = CoreApp.GetSystemVariable("BACKGROUNDPLOT");
        CoreApp.SetSystemVariable("BACKGROUNDPLOT", (short)0);
        var lm = LayoutManager.Current;
        string original = lm.CurrentLayout;
        var working = HostApplicationServices.WorkingDatabase;
        try
        {
            SheetOps.MakeCurrent(area.Layout);
            var db = doc.Database;
            using var tr = db.TransactionManager.StartTransaction();
            var layout = (Layout)tr.GetObject(lm.GetLayoutId(area.Layout), OpenMode.ForRead);
            using var ps = new PlotSettings(layout.ModelType);
            ps.CopyFrom(layout);
            var v = PlotSettingsValidator.Current;
            v.SetPlotConfigurationName(ps, plotter, null);
            v.RefreshLists(ps);
            bool portrait = false;
            if (area.Window is Extents2d w) portrait = w.MaxPoint.Y - w.MinPoint.Y > w.MaxPoint.X - w.MinPoint.X;
            else if (!layout.ModelType)
            {
                var size = layout.PlotPaperSize;
                bool rotated = layout.PlotRotation is PlotRotation.Degrees090 or PlotRotation.Degrees270;
                portrait = rotated ? size.X > size.Y : size.Y > size.X;
            }
            var media = Media(v, ps, width, false);
            v.SetPlotConfigurationName(ps, plotter, media.Name);
            v.SetPlotRotation(ps, portrait ? PlotRotation.Degrees090 : PlotRotation.Degrees000);
            if (area.Window is Extents2d win)
            {
                v.SetPlotWindowArea(ps, win);
                v.SetPlotType(ps, Autodesk.AutoCAD.DatabaseServices.PlotType.Window);
            }
            else v.SetPlotType(ps, layout.ModelType ? Autodesk.AutoCAD.DatabaseServices.PlotType.Extents : Autodesk.AutoCAD.DatabaseServices.PlotType.Layout);
            v.SetUseStandardScale(ps, true);
            v.SetStdScaleType(ps, StdScaleType.ScaleToFit);
            v.SetPlotCentered(ps, true);

            using var info = new PlotInfo { Layout = layout.ObjectId, OverrideSettings = ps };
            using var infoValidator = new PlotInfoValidator { MediaMatchingPolicy = MatchingPolicy.MatchEnabled };
            infoValidator.Validate(info);
            using var engine = PlotFactory.CreatePublishEngine();
            engine.BeginPlot(null, null);
            engine.BeginDocument(info, doc.Name, null, 1, true, target);
            using (var page = new PlotPageInfo())
            {
                engine.BeginPage(page, info, true, null);
                engine.BeginGenerateGraphics(null);
                engine.EndGenerateGraphics(null);
                engine.EndPage(null);
            }
            engine.EndDocument(null);
            engine.EndPlot(null);
            tr.Commit();
            if (!File.Exists(target)) throw new InvalidOperationException($"the plot finished but {target} was not written.");
            return portrait ? (media.H, media.W) : (media.W, media.H);
        }
        finally
        {
            try { SheetOps.MakeCurrent(original); } catch { /* keep going */ }
            try { CoreApp.SetSystemVariable("BACKGROUNDPLOT", oldBackground); } catch { /* keep going */ }
            try { if (HostApplicationServices.WorkingDatabase != working) HostApplicationServices.WorkingDatabase = working; } catch { }
        }
    }

    // ---------------------------------------------------------------- plot_image (edit: a file)

    private static object PlotImage(EditContext c, JsonElement p)
    {
        const string op = "plot_image";
        string path = NeedFullPath(p, "path", op, write: true);
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg")) throw new ArgumentException($"{op}: path must end in .png or .jpg.");
        DocumentOps.CheckWritable(p, op, path);
        int width = IntParam(p, "width", 1600, 320, 8000);
        var area = AreaParam(c.Db, c.Tr, p, op);
        var doc = c.Doc;
        c.AfterCommit.Add(() =>
        {
            var size = Plot(doc, area, ext == ".png" ? PngPlotter : JpgPlotter, width, path);
            Audit.Write(op, new { path, layout = area.Layout, size });
        });
        return new
        {
            queued = true, path, layout = area.Layout,
            window = area.Window is Extents2d w ? new[] { new[] { R3(w.MinPoint.X), R3(w.MinPoint.Y) }, new[] { R3(w.MaxPoint.X), R3(w.MaxPoint.Y) } } : null,
            note = "Plotted after the batch is committed with AutoCAD's raster plotter (the nearest of its pixel sizes to 'width').",
        };
    }

    // ---------------------------------------------------------------- view_snapshot (read: an image for the client)

    /// <summary>A PNG of a model-space window, of objects, of the model extents or of a layout, returned as base64 for
    /// the MCP server to hand to the client as an image. Plots to a temporary file and deletes it.</summary>
    public static object ViewSnapshot(JsonElement p)
    {
        const string op = "view_snapshot";
        int width = IntParam(p, "width", 1280, 320, 2400);
        var doc = ActiveDoc();
        Area area;
        using (var tr = doc.Database.TransactionManager.StartTransaction())
        {
            area = AreaParam(doc.Database, tr, p, op);
            tr.Commit();
        }
        string work = Path.Combine(Path.GetTempPath(), "C3dMcpBridge");
        Directory.CreateDirectory(work);
        string file = Path.Combine(work, $"snapshot_{Guid.NewGuid():N}.png");
        try
        {
            (int W, int H) size;
            using (doc.LockDocument()) size = Plot(doc, area, PngPlotter, width, file);
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length > MaxSnapshotBytes) throw new InvalidOperationException($"{op}: the image is {bytes.Length / 1024} KB; ask for a smaller width.");
            return new
            {
                image = new { mimeType = "image/png", data = Convert.ToBase64String(bytes) },
                width = size.W, height = size.H, bytes = bytes.Length, layout = area.Layout,
                window = area.Window is Extents2d w ? new[] { new[] { R3(w.MinPoint.X), R3(w.MinPoint.Y) }, new[] { R3(w.MaxPoint.X), R3(w.MaxPoint.Y) } } : null,
                note = "A plot of the area on white paper (PublishToWeb PNG.pc3), fitted and centred; up is north (+Y) in model space.",
            };
        }
        finally
        {
            try { File.Delete(file); } catch { /* temp file */ }
        }
    }
}
