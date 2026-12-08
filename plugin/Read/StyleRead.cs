namespace C3dMcpBridge;

/// <summary>Style names (read only).</summary>
internal static class StyleRead
{
    public static object ListStyles(JsonElement p)
    {
        string kind = NeedStr(p, "kind");
        return WithRead((db, tr) =>
        {
            var rows = Styles.Collection(Civ, kind).Cast<ObjectId>()
                .Select(id => new { name = Styles.NameOf(tr.GetObject(id, OpenMode.ForRead)), handle = H(id) }).ToList();
            return new
            {
                kind, count = rows.Count, styles = rows,
                note = "An edit operation that gives no style name uses 'Standard' when the drawing has it, otherwise the first style listed.",
            };
        });
    }

    /// <summary>What a style contains: for a label style its components and their text; for a band style its title and size;
    /// for a profile view band set its bands. Used to find out what a template's styles show before using them.</summary>
    public static object GetStyle(JsonElement p)
    {
        string kind = NeedStr(p, "kind"), name = NeedStr(p, "name");
        return WithRead<object>((db, tr) =>
        {
            var id = Styles.Id(Styles.Collection(Civ, kind), name, kind + " style");
            var style = tr.GetObject(id, OpenMode.ForRead);
            switch (style)
            {
                case CivilStyles.LabelStyle label:
                    var parts = new List<object>();
                    foreach (var type in Enum.GetValues<CivilStyles.LabelStyleComponentType>())
                    {
                        if (!label.IsSupportedComponent(type)) continue;
                        foreach (ObjectId cid in label.GetComponents(type))
                        {
                            var comp = tr.GetObject(cid, OpenMode.ForRead);
                            parts.Add(comp is CivilStyles.LabelStyleTextComponent t
                                ? new { type = type.ToString(), name = t.General.Name, contents = Safe(() => t.Text.Contents.Value),
                                        height = Safe(() => t.Text.Height.Value), attachment = Safe(() => t.Text.Attachment.Value.ToString()),
                                        xOffset = Safe(() => t.Text.XOffset.Value),
                                        yOffset = Safe(() => t.Text.YOffset.Value), visible = Safe(() => t.General.Visible.Value) }
                                : new { type = type.ToString(), name = Styles.NameOf(comp) ?? "", contents = (object?)null, height = (object?)null,
                                        attachment = (object?)null, xOffset = (object?)null, yOffset = (object?)null, visible = (object?)null });
                        }
                    }
                    var drag = Safe(() => StyleEditOps.DraggedStateOut(label));
                    return new
                    {
                        kind, name, styleType = style.GetType().Name, components = parts, children = Safe(() => label.ChildrenCount),
                        dragged = drag, settable = Settable(style, p),
                    };
                case CivilStyles.BandStyle band:
                    return new
                    {
                        kind, name, bandType = band.BandType.ToString(), title = Safe(() => band.Text), height = Safe(() => band.BandHeight),
                        titleBoxWidth = Safe(() => band.TextBoxWidth), textHeight = Safe(() => band.TextHeight),
                        note = "The labels inside a band style (what it writes at each station) cannot be read or edited through the .NET API; check them in Civil 3D's band style dialog.",
                    };
                case CivilStyles.ProfileViewBandSetStyle set:
                    object Items(CivilStyles.ProfileViewBandSetItemCollection items) =>
                        Enumerable.Range(0, items.Count).Select(i => items[i]).Select(b => new
                        {
                            bandType = b.BandType.ToString(), style = Styles.NameOf(tr, b.BandStyleId), gap = b.Gap,
                            showLabels = Safe(() => b.ShowLabels), labelStart = Safe(() => b.LabelAtStartStation),
                            labelEnd = Safe(() => b.LabelAtEndStation),
                        }).ToList();
                    return new { kind, name, bottom = Items(set.GetBottomBandSetItems()), top = Items(set.GetTopBandSetItems()) };
                default:
                    return new { kind, name, styleType = style.GetType().Name, settable = Settable(style, p), display = Display(style, p) };
            }
        });
    }

    /// <summary>
    /// The values style_set accepts on this style, as {path: current value}. 'filter' keeps the paths that contain it.
    /// Label styles list theirs only with properties: true (they have hundreds).
    /// </summary>
    private static object? Settable(DBObject style, JsonElement p)
    {
        bool want = BoolParam(p, "properties") ?? style is not CivilStyles.LabelStyle;
        if (!want) return null;
        string? filter = StrParam(p, "filter");
        var rows = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        foreach (var leaf in PropValues.Leaves(style))
            if (filter == null || leaf.Path.Contains(filter, StringComparison.OrdinalIgnoreCase)) rows[leaf.Path] = PropValues.Get(leaf);
        return rows;
    }

    /// <summary>The display / hatch / marker / label components style_display_set accepts, with their current values.</summary>
    private static object? Display(DBObject style, JsonElement p)
    {
        if (style is not CivilStyles.StyleBase sb || style is CivilStyles.LabelStyle) return null;
        if (BoolParam(p, "display") == false) return null;
        // Reading the display components of these styles while they are open for read stops Civil 3D 2027 (seen on
        // 6 Dec 2026 with 'Basic' assembly and intersection styles); opened for write, as style_display_set does, they read fine.
        if (style is CivilStyles.AssemblyStyle or CivilStyles.IntersectionStyle)
            return new
            {
                note = $"Not listed here: Civil 3D stops when a {style.GetType().Name}'s display components are read without write access. " +
                       "style_display_set with component \"all\", one value (e.g. visible: true) and dry_run: true lists them with their current values, " +
                       "changing nothing.",
            };
        string? filter = StrParam(p, "filter");
        return StyleEditOps.Components(sb)
            .Where(x => filter == null || (x.component ?? x.part).Contains(filter, StringComparison.OrdinalIgnoreCase) || x.view.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .Select(x => new { x.part, x.view, x.component, values = StyleEditOps.Describe(x.target) }).Take(400).ToList();
    }
}
