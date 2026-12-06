using System.Reflection;

namespace C3dMcpBridge;

/// <summary>
/// Editing Civil 3D styles (v0.27): any settable value of a style by property path (style_set: profile and section
/// view graph / axes / grid / titles, surface contour intervals, point markers, label style properties, ...), the
/// display and hatch components of object styles per view (style_display_set), the components of an existing label
/// style (label_style_edit), and copying styles between this drawing and another drawing or template (style_transfer).
/// get_style lists the paths, values and display components these operations accept.
/// </summary>
internal static class StyleEditOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["style_set"] = StyleSet;
        ops["style_display_set"] = StyleDisplaySet;
        ops["label_style_edit"] = LabelStyleEdit;
        ops["style_transfer"] = StyleTransfer;
    }

    private static CivilStyles.StyleBase OpenStyle(EditContext c, JsonElement p, OpenMode mode)
    {
        string kind = NeedStr(p, "kind"), name = NeedStr(p, "name");
        var styles = Styles.Collection(c.Civ, kind);
        ObjectId id;
        try { id = styles[name]; }
        catch { throw new ArgumentException($"{kind} style '{name}' not found. Use list_styles kind {kind}."); }
        return (CivilStyles.StyleBase)c.Tr.GetObject(id, mode);
    }

    // ---------------------------------------------------------------- style_set

    private static object StyleSet(EditContext c, JsonElement p)
    {
        if (!p.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("style_set: give values as {\"path\": value, ...}, e.g. {\"graph_style.vertical_exaggeration\": 10}. get_style lists the paths.");
        var style = OpenStyle(c, p, OpenMode.ForWrite);
        var rows = new List<object>();
        foreach (var kv in values.EnumerateObject())
        {
            var leaf = PropValues.Find(style, kv.Name);
            var (before, after) = PropValues.Set(leaf, kv.Value);
            rows.Add(new { path = leaf.Path, before, after });
        }
        if (rows.Count == 0) throw new ArgumentException("style_set: values is empty.");
        if (StrParam(p, "description") is string d) style.Description = d;
        return new { kind = NeedStr(p, "kind"), name = NeedStr(p, "name"), changed = rows };
    }

    // ---------------------------------------------------------------- display components

    /// <summary>
    /// The accessor methods of a style for one view and part: GetDisplayStylePlan(enum), GetHatchStyleProfile(enum),
    /// GetMarkerDisplayStyleSection(), GetLabelDisplayStylePlan(), ... (found by name, so every style type works).
    /// </summary>
    internal static readonly string[] Views = { "plan", "model", "profile", "section" };

    internal static string Prefix(string part) => part switch
    {
        "hatch" => "GetHatchStyle",
        "marker" => "GetMarkerDisplayStyle",
        "label" => "GetLabelDisplayStyle",
        _ => "GetDisplayStyle",
    };

    internal static MethodInfo? Accessor(Type styleType, string part, string view) =>
        styleType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                 .FirstOrDefault(m => m.Name.Equals(Prefix(part) + char.ToUpperInvariant(view[0]) + view.Substring(1), StringComparison.Ordinal)
                                      && m.GetParameters().Length <= 1);

    /// <summary>Every (part, view, component) a style offers, for get_style and for component "all".</summary>
    internal static IEnumerable<(string part, string view, string? component, object target)> Components(CivilStyles.StyleBase style)
    {
        foreach (var part in new[] { "display", "hatch", "marker", "label" })
            foreach (var view in Views)
            {
                var m = Accessor(style.GetType(), part, view);
                if (m == null) continue;
                var ps = m.GetParameters();
                if (ps.Length == 0)
                {
                    object? t = null;
                    try { t = m.Invoke(style, null); } catch { }
                    if (t != null) yield return (part, view, null, t);
                    continue;
                }
                if (!ps[0].ParameterType.IsEnum) continue;
                foreach (var v in Enum.GetValues(ps[0].ParameterType))
                {
                    object? t = null;
                    try { t = m.Invoke(style, new[] { v }); } catch { }
                    if (t != null) yield return (part, view, v.ToString(), t);
                }
            }
    }

    private static readonly string[] DisplayKeys = { "visible", "color", "layer", "linetype", "lineweight", "linetype_scale", "plot_style" };
    private static readonly string[] HatchKeys = { "pattern", "angle_deg", "scale", "spacing", "hatch_type", "double", "use_object_angle" };

    /// <summary>The values of a display or hatch component, for replies.</summary>
    internal static object Describe(object target) => target switch
    {
        CivilStyles.DisplayStyle d => new
        {
            visible = Safe(() => d.Visible), color = Safe(() => PropValues.ColorOut(d.Color)), layer = Safe(() => d.Layer),
            linetype = Safe(() => d.Linetype), lineweight = Safe(() => PropValues.LineWeightOut(d.Lineweight)),
            linetypeScale = Safe(() => R3(d.LinetypeScale)),
        },
        CivilStyles.HatchDisplayStyle h => new
        {
            pattern = Safe(() => h.Pattern), angleDeg = Safe(() => Deg(h.Angle)), scale = Safe(() => R3(h.ScaleFactor)),
            spacing = Safe(() => R3(h.Spacing)), hatchType = Safe(() => h.HatchType.ToString()),
        },
        _ => new { type = target.GetType().Name },
    };

    /// <summary>The layer, created (default properties) when the drawing does not have it.</summary>
    internal static void EnsureLayer(EditContext c, string name)
    {
        var lt = (LayerTable)c.Tr.GetObject(c.Db.LayerTableId, OpenMode.ForRead);
        if (lt.Has(name)) return;
        CheckSymbolName(name, "layer");
        lt.UpgradeOpen();
        var l = new LayerTableRecord { Name = name };
        lt.Add(l);
        c.Tr.AddNewlyCreatedDBObject(l, true);
        c.Warn($"layer '{name}' did not exist and was created.");
    }

    private static List<string> Apply(EditContext c, object target, JsonElement s)
    {
        var changed = new List<string>();
        switch (target)
        {
            case CivilStyles.DisplayStyle d:
                if (HatchKeys.Any(k => Has(s, k))) throw new ArgumentException("style_display_set: pattern / angle / scale are hatch values; give part: \"hatch\".");
                if (BoolParam(s, "visible") is bool vis) { d.Visible = vis; changed.Add("visible"); }
                if (s.TryGetProperty("color", out var col) && col.ValueKind != JsonValueKind.Null) { d.Color = PropValues.Color(col, "color"); changed.Add("color"); }
                if (StrParam(s, "layer") is string layer)
                {
                    // A style component may name a layer the drawing does not have yet; create it rather than fail at display time.
                    if (layer != "0" && layer.Length > 0) EnsureLayer(c, layer);
                    d.Layer = layer; changed.Add("layer");
                }
                if (StrParam(s, "linetype") is string lt) { d.Linetype = lt; changed.Add("linetype"); }
                if (s.TryGetProperty("lineweight", out var lw) && lw.ValueKind != JsonValueKind.Null) { d.Lineweight = PropValues.LineWeight(lw, "lineweight"); changed.Add("lineweight"); }
                if (PositiveParam(s, "linetype_scale") is double lts) { d.LinetypeScale = lts; changed.Add("linetype scale"); }
                if (StrParam(s, "plot_style") is string ps) { d.PlotStyle = ps; changed.Add("plot style"); }
                break;
            case CivilStyles.HatchDisplayStyle h:
                if (DisplayKeys.Any(k => Has(s, k))) throw new ArgumentException("style_display_set: visible / color / layer belong to part \"display\"; a hatch component takes pattern, angle_deg, scale, spacing, hatch_type.");
                if (TextOrNull(s, "hatch_type") is string)
                {
                    h.HatchType = (CivilStyles.HatchType)PropValues.To(typeof(CivilStyles.HatchType), s.GetProperty("hatch_type"), "hatch_type")!;
                    changed.Add("hatch type");
                }
                if (StrParam(s, "pattern") is string pat) { h.Pattern = pat; changed.Add("pattern"); }
                if (DblParam(s, "angle_deg") is double ang) { h.Angle = Rad(ang); changed.Add("angle"); }
                if (PositiveParam(s, "scale") is double sc) { h.ScaleFactor = sc; changed.Add("scale"); }
                if (PositiveParam(s, "spacing") is double sp) { h.Spacing = sp; changed.Add("spacing"); }
                if (BoolParam(s, "double") is bool dbl) { h.IsDoubleHatch = dbl; changed.Add("double"); }
                if (BoolParam(s, "use_object_angle") is bool uoa) { h.UseAngleOfObject = uoa; changed.Add("use object angle"); }
                break;
            default:
                throw new ArgumentException($"style_display_set: {target.GetType().Name} cannot be changed here.");
        }
        if (changed.Count == 0)
            throw new ArgumentException("style_display_set: each item needs at least one value: visible, color, layer, linetype, lineweight, linetype_scale (display) or pattern, angle_deg, scale, spacing (hatch).");
        return changed;
    }

    private static object StyleDisplaySet(EditContext c, JsonElement p)
    {
        var style = OpenStyle(c, p, OpenMode.ForWrite);
        var rows = new List<object>();
        foreach (var s in NeedArr(p, "components", 200))
        {
            string part = Choice(s, "part", "display", "display", "hatch", "marker", "label");
            string view = Choice(s, "view", StrParam(p, "view") ?? "plan", Views);
            var m = Accessor(style.GetType(), part, view)
                    ?? throw new ArgumentException($"style_display_set: a {style.GetType().Name} has no {part} components in {view} view. " +
                        "get_style lists what it has.");
            var ps = m.GetParameters();
            string? comp = StrParam(s, "component");
            var targets = new List<(string? name, object target)>();
            if (ps.Length == 0)
            {
                targets.Add((null, m.Invoke(style, null)!));
            }
            else
            {
                var enumType = ps[0].ParameterType;
                if (comp == null) throw new ArgumentException($"style_display_set: give component (one of: {string.Join(", ", Enum.GetNames(enumType))}, or \"all\").");
                if (SameName(comp, "all"))
                    foreach (var v in Enum.GetValues(enumType))
                    {
                        object? t = null;
                        try { t = m.Invoke(style, new[] { v }); } catch { }
                        if (t != null) targets.Add((v.ToString(), t));
                    }
                else
                {
                    string? match = Enum.GetNames(enumType).FirstOrDefault(n => PropValues.Loose(n, comp))
                                    ?? throw new ArgumentException($"style_display_set: component '{comp}' is not one of: {string.Join(", ", Enum.GetNames(enumType))}.");
                    object t;
                    try { t = m.Invoke(style, new[] { Enum.Parse(enumType, match) })!; }
                    catch (TargetInvocationException ex) { throw new ArgumentException($"style_display_set: {match}: {ex.InnerException?.Message ?? ex.Message}"); }
                    targets.Add((match, t));
                }
            }
            foreach (var (name, target) in targets)
            {
                var changed = Apply(c, target, s);
                rows.Add(new { part, view, component = name, changed, now = Describe(target) });
            }
        }
        return new { kind = NeedStr(p, "kind"), name = NeedStr(p, "name"), updated = rows.Count, components = rows };
    }

    // ---------------------------------------------------------------- label_style_edit

    private static object LabelStyleEdit(EditContext c, JsonElement p)
    {
        string kind = NeedStr(p, "kind"), name = NeedStr(p, "name");
        var style = OpenStyle(c, p, OpenMode.ForWrite) as CivilStyles.LabelStyle
                    ?? throw new ArgumentException($"label_style_edit: '{kind}' is not a label style kind (pipe_label, structure_label, point_label, ...).");
        // existing components by name
        var byName = new Dictionary<string, (CivilStyles.LabelStyleComponentType type, ObjectId id)>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in Enum.GetValues<CivilStyles.LabelStyleComponentType>())
        {
            if (!style.IsSupportedComponent(type)) continue;
            foreach (ObjectId cid in style.GetComponents(type))
                if (Styles.ComponentName(c.Tr.GetObject(cid, OpenMode.ForRead)) is string n && !byName.ContainsKey(n)) byName[n] = (type, cid);
        }
        var rows = new List<object>();
        foreach (var s in ArrParam(p, "components", 50))
        {
            string cname = NeedStr(s, "name");
            if (!byName.TryGetValue(cname, out var found))
                throw new ArgumentException($"label_style_edit: '{name}' has no component '{cname}'. It has: {string.Join(", ", byName.Keys)}.");
            if (BoolParam(s, "remove") ?? false)
            {
                style.RemoveComponent(cname);
                rows.Add(new { component = cname, changed = new[] { "removed" } });
                continue;
            }
            var comp = c.Tr.GetObject(found.id, OpenMode.ForWrite);
            var changed = new List<string>();
            if (comp is CivilStyles.LabelStyleTextComponent t)
            {
                if (StrParam(s, "text") is string text) { t.Text.Contents.Value = text; changed.Add("text"); }
                if (PositiveParam(s, "height") is double mm) { t.Text.Height.Value = mm / 1000.0; changed.Add("height"); }
                if (s.TryGetProperty("color", out var col) && col.ValueKind != JsonValueKind.Null) { t.Text.Color.Value = PropValues.Color(col, "color"); changed.Add("color"); }
                if (StrParam(s, "attachment") is string) { t.Text.Attachment.Value = EnumParam(s, "attachment", Autodesk.Civil.LabelTextAttachmentType.MiddleCenter); changed.Add("attachment"); }
                if (DblParam(s, "x_offset") is double dx) { t.Text.XOffset.Value = dx / 1000.0; changed.Add("x offset"); }
                if (DblParam(s, "y_offset") is double dy) { t.Text.YOffset.Value = dy / 1000.0; changed.Add("y offset"); }
                if (DblParam(s, "angle_deg") is double ad) { t.Text.Angle.Value = Rad(ad); changed.Add("angle"); }
                if (BoolParam(s, "visible") is bool vis) { t.General.Visible.Value = vis; changed.Add("visible"); }
                if (BoolParam(s, "border") is bool b) { t.Border.Visible.Value = b; changed.Add("border"); }
            }
            else
            {
                // other component types (lines, blocks, ticks, arrows): visibility through their General group
                var general = comp.GetType().GetProperty("General")?.GetValue(comp);
                var visible = general?.GetType().GetProperty("Visible")?.GetValue(general) as Autodesk.Civil.PropertyBoolean;
                if (BoolParam(s, "visible") is bool vis)
                {
                    if (visible == null) throw new ArgumentException($"label_style_edit: component '{cname}' has no visibility setting.");
                    visible.Value = vis; changed.Add("visible");
                }
                if (Has(s, "text") || Has(s, "height") || Has(s, "color"))
                    throw new ArgumentException($"label_style_edit: '{cname}' is a {found.type} component; text, height and color are for text components.");
            }
            if (StrParam(s, "rename") is { Length: > 0 } nn)
            {
                var general = comp.GetType().GetProperty("General")?.GetValue(comp);
                var np = general?.GetType().GetProperty("Name");
                if (np == null || !np.CanWrite) throw new ArgumentException($"label_style_edit: component '{cname}' cannot be renamed.");
                np.SetValue(general, nn); changed.Add("renamed");
            }
            if (changed.Count == 0) throw new ArgumentException($"label_style_edit: give something to change for '{cname}' (text, height, color, attachment, x_offset, y_offset, angle_deg, visible, border, rename, remove).");
            rows.Add(new { component = cname, type = found.type.ToString(), changed });
        }
        // new text components
        var added = new List<string>();
        foreach (var s in ArrParam(p, "add", 20))
        {
            string cname = NeedStr(s, "name");
            if (byName.ContainsKey(cname)) throw new ArgumentException($"label_style_edit: component '{cname}' already exists; change it under 'components'.");
            var comp = (CivilStyles.LabelStyleTextComponent)c.Tr.GetObject(style.AddComponent(cname, CivilStyles.LabelStyleComponentType.Text), OpenMode.ForWrite);
            comp.Text.Contents.Value = NeedStr(s, "text");
            if (PositiveParam(s, "height") is double mm) comp.Text.Height.Value = mm / 1000.0;
            comp.Text.Attachment.Value = EnumParam(s, "attachment", Autodesk.Civil.LabelTextAttachmentType.MiddleCenter);
            if (DblParam(s, "x_offset") is double dx) comp.Text.XOffset.Value = dx / 1000.0;
            if (DblParam(s, "y_offset") is double dy) comp.Text.YOffset.Value = dy / 1000.0;
            added.Add(cname);
        }
        var dragged = Has(p, "dragged_state") ? DraggedStateSet(style, p.GetProperty("dragged_state")) : new List<string>();
        var leader = Has(p, "leader") ? LeaderSet(style, p.GetProperty("leader")) : new List<string>();
        if (rows.Count == 0 && added.Count == 0 && dragged.Count == 0 && leader.Count == 0)
            throw new ArgumentException("label_style_edit: give components (changes to existing ones), add (new text components), dragged_state and / or leader.");
        return new
        {
            kind, name, changed = rows, added, draggedState = dragged.Count > 0 ? dragged : null, leader = leader.Count > 0 ? leader : null,
            note = dragged.Count > 0 ? "dragged_state applies to labels of this style once they are dragged from their anchor; get_style shows it." : null,
        };
    }

    // ---------------------------------------------------------------- dragged state and leader of a label style

    private static readonly string[] DraggedKeyList = { "display", "leader_attachment", "leader_justification", "border", "border_type",
                                                        "background_mask", "gap", "text_height", "max_text_width", "color", "linetype", "lineweight" };
    private static readonly string DraggedKeys = string.Join(", ", DraggedKeyList);

    /// <summary>How the labels of a style look once dragged from their anchor (Civil 3D's Dragged State tab).</summary>
    internal static List<string> DraggedStateSet(CivilStyles.LabelStyle style, JsonElement d)
    {
        const string op = "label_style_edit dragged_state";
        if (d.ValueKind != JsonValueKind.Object) throw new ArgumentException($"{op}: give an object, e.g. {{\"display\": \"stacked_text\"}}.");
        var ds = style.Properties.DraggedStateComponents;
        var done = new List<string>();
        if (Has(d, "display"))
        {
            ds.DisplayType.Value = Choice(d, "display", "", "composed", "stacked_text") == "composed"
                ? Autodesk.Civil.LabelContentDisplayType.Composed : Autodesk.Civil.LabelContentDisplayType.StackedText;
            done.Add("display");
        }
        if (Has(d, "leader_attachment"))
        {
            ds.LeaderAttachment.Value = Choice(d, "leader_attachment", "", "top_of_top_line", "middle_of_top_line", "middle",
                                               "middle_of_bottom_line", "bottom_of_bottom_line") switch
            {
                "top_of_top_line" => Autodesk.Civil.LeaderAttachmentType.LeaderTopOfTopLine,
                "middle_of_top_line" => Autodesk.Civil.LeaderAttachmentType.LeaderMiddleOfTopLine,
                "middle_of_bottom_line" => Autodesk.Civil.LeaderAttachmentType.LeaderMiddleOfBottomLine,
                "bottom_of_bottom_line" => Autodesk.Civil.LeaderAttachmentType.LeaderBottomOfBottomLine,
                _ => Autodesk.Civil.LeaderAttachmentType.LeaderMiddle,
            };
            done.Add("leader attachment");
        }
        if (BoolParam(d, "leader_justification") is bool lj) { ds.LeaderJustification.Value = lj; done.Add("leader justification"); }
        if (BoolParam(d, "border") is bool b) { ds.BorderVisibility.Value = b; done.Add("border"); }
        if (Has(d, "border_type"))
        {
            ds.BorderType.Value = Choice(d, "border_type", "", "rectangular", "rounded_rectangular", "circular") switch
            {
                "rounded_rectangular" => Autodesk.Civil.TextBorderType.RoundedRectangular,
                "circular" => Autodesk.Civil.TextBorderType.Circular,
                _ => Autodesk.Civil.TextBorderType.Rectangular,
            };
            done.Add("border type");
        }
        if (BoolParam(d, "background_mask") is bool m) { ds.UseBackgroundMask.Value = m; done.Add("background mask"); }
        if (DblParam(d, "gap") is double gap)
        {
            if (gap < 0) throw new ArgumentException($"{op}: gap cannot be negative.");
            ds.Gap.Value = gap / 1000.0; done.Add("gap");
        }
        if (PositiveParam(d, "text_height") is double th) { ds.TextHeight.Value = th / 1000.0; done.Add("text height"); }
        if (DblParam(d, "max_text_width") is double w)
        {
            if (w < 0) throw new ArgumentException($"{op}: max_text_width cannot be negative (0 = no limit).");
            ds.MaxTextWidth.Value = w / 1000.0; done.Add("max text width");
        }
        if (d.TryGetProperty("color", out var col) && col.ValueKind != JsonValueKind.Null) { ds.Color.Value = PropValues.Color(col, "color"); done.Add("color"); }
        if (StrParam(d, "linetype") is { Length: > 0 } lt) { ds.Linetype.Value = lt; done.Add("linetype"); }
        if (d.TryGetProperty("lineweight", out var lw) && lw.ValueKind != JsonValueKind.Null) { ds.Lineweight.Value = PropValues.LineWeight(lw, "lineweight"); done.Add("lineweight"); }
        var unknown = d.EnumerateObject().Select(x => x.Name).Where(n => !DraggedKeyList.Contains(n)).ToList();
        if (unknown.Count > 0) throw new ArgumentException($"{op}: unknown setting {string.Join(", ", unknown)}. It takes: {DraggedKeys}.");
        if (done.Count == 0) throw new ArgumentException($"{op}: give at least one of {DraggedKeys}.");
        return done;
    }

    private static readonly string[] LeaderKeyList = { "visible", "color", "linetype", "lineweight", "arrowhead_size", "arrowhead_style", "shape" };
    private static readonly string LeaderKeys = string.Join(", ", LeaderKeyList);

    /// <summary>The leader of a label style (shown when a label is dragged away from its anchor).</summary>
    internal static List<string> LeaderSet(CivilStyles.LabelStyle style, JsonElement d)
    {
        const string op = "label_style_edit leader";
        if (d.ValueKind != JsonValueKind.Object) throw new ArgumentException($"{op}: give an object, e.g. {{\"visible\": true}}.");
        var ld = style.Properties.Leader;
        var done = new List<string>();
        if (BoolParam(d, "visible") is bool v) { ld.Visibility.Value = v; done.Add("visible"); }
        if (d.TryGetProperty("color", out var col) && col.ValueKind != JsonValueKind.Null) { ld.Color.Value = PropValues.Color(col, "color"); done.Add("color"); }
        if (StrParam(d, "linetype") is { Length: > 0 } lt) { ld.Linetype.Value = lt; done.Add("linetype"); }
        if (d.TryGetProperty("lineweight", out var lw) && lw.ValueKind != JsonValueKind.Null) { ld.Lineweight.Value = PropValues.LineWeight(lw, "lineweight"); done.Add("lineweight"); }
        if (PositiveParam(d, "arrowhead_size") is double a) { ld.ArrowheadSize.Value = a / 1000.0; done.Add("arrowhead size"); }
        if (StrParam(d, "arrowhead_style") is { Length: > 0 } ah) { ld.ArrowheadStyle.Value = ah; done.Add("arrowhead style"); }
        if (Has(d, "shape"))
        {
            ld.Shape.Value = Choice(d, "shape", "", "straight", "spline") == "spline"
                ? Autodesk.Civil.LeaderShapeType.Spline : Autodesk.Civil.LeaderShapeType.Straight;
            done.Add("shape");
        }
        var unknown = d.EnumerateObject().Select(x => x.Name).Where(n => !LeaderKeyList.Contains(n)).ToList();
        if (unknown.Count > 0) throw new ArgumentException($"{op}: unknown setting {string.Join(", ", unknown)}. It takes: {LeaderKeys}.");
        if (done.Count == 0) throw new ArgumentException($"{op}: give at least one of {LeaderKeys}.");
        return done;
    }

    /// <summary>Dragged state and leader of a label style as get_style reports them (lengths in mm on paper).</summary>
    internal static object DraggedStateOut(CivilStyles.LabelStyle style)
    {
        var ds = style.Properties.DraggedStateComponents;
        var ld = style.Properties.Leader;
        static double? Mm(Func<double> f) { try { return Math.Round(f() * 1000.0, 3); } catch { return null; } }
        return new
        {
            draggedState = new
            {
                display = Safe(() => ds.DisplayType.Value == Autodesk.Civil.LabelContentDisplayType.Composed ? "composed" : "stacked_text"),
                leaderAttachment = Safe(() => ds.LeaderAttachment.Value.ToString()), leaderJustification = Safe(() => ds.LeaderJustification.Value),
                border = Safe(() => ds.BorderVisibility.Value), borderType = Safe(() => ds.BorderType.Value.ToString()),
                backgroundMask = Safe(() => ds.UseBackgroundMask.Value), gap = Mm(() => ds.Gap.Value), textHeight = Mm(() => ds.TextHeight.Value),
                maxTextWidth = Mm(() => ds.MaxTextWidth.Value), color = Safe(() => PropValues.ColorOut(ds.Color.Value)),
                linetype = Safe(() => ds.Linetype.Value), lineweight = Safe(() => PropValues.LineWeightOut(ds.Lineweight.Value)),
            },
            leader = new
            {
                visible = Safe(() => ld.Visibility.Value), color = Safe(() => PropValues.ColorOut(ld.Color.Value)), linetype = Safe(() => ld.Linetype.Value),
                lineweight = Safe(() => PropValues.LineWeightOut(ld.Lineweight.Value)), arrowheadSize = Mm(() => ld.ArrowheadSize.Value),
                arrowheadStyle = Safe(() => ld.ArrowheadStyle.Value), shape = Safe(() => ld.Shape.Value.ToString()),
            },
        };
    }

    // ---------------------------------------------------------------- style_transfer

    /// <summary>
    /// Copy styles from another drawing or template into this one (import), or from this drawing into another file
    /// (export). Civil 3D brings what a style depends on (child label styles, marker styles) with it. An export writes
    /// the other file after this batch commits; that file must not be open in Civil 3D.
    /// </summary>
    private static object StyleTransfer(EditContext c, JsonElement p)
    {
        string direction = Choice(p, "direction", "", "import", "export");
        string kind = NeedStr(p, "kind");
        string file = NeedFullPath(p, "file", "style_transfer", write: direction == "export");
        if (!new[] { ".dwg", ".dwt" }.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("style_transfer: file must be a .dwg or .dwt.");
        if (!File.Exists(file)) throw new ArgumentException($"style_transfer: file not found: {file}");
        if (SameName(file, c.Doc.Name)) throw new ArgumentException("style_transfer: file is this drawing.");
        var names = StrList(p, "names", 500);
        var resolve = Choice(p, "conflict", "ignore", "ignore", "rename", "override") switch
        {
            "rename" => Autodesk.Civil.StyleConflictResolverType.Rename,
            "override" => Autodesk.Civil.StyleConflictResolverType.Override,
            _ => Autodesk.Civil.StyleConflictResolverType.Ignore,
        };

        if (direction == "import")
        {
            using var side = new Database(false, true);
            side.ReadDwgFile(file, FileOpenMode.OpenForReadAndAllShare, true, null);
            side.CloseInput(true);
            var sideCiv = CivilDoc.GetCivilDocument(side);
            var from = Styles.Collection(sideCiv, kind);
            var ids = new ObjectIdCollection();
            var missing = new List<string>();
            foreach (var n in names)
            {
                try { ids.Add(from[n]); } catch { missing.Add(n); }
            }
            if (missing.Count > 0)
                throw new ArgumentException($"style_transfer: {Path.GetFileName(file)} has no {kind} style named {string.Join(", ", missing.Select(m => $"'{m}'"))}.");
            var here = Styles.Collection(c.Civ, kind);
            var existed = names.Where(n => { try { return !here[n].IsNull; } catch { return false; } }).ToList();
            CivilStyles.StyleBase.ExportTo(ids, c.Db, resolve);
            return new
            {
                direction, kind, file, styles = names, alreadyHere = existed,
                note = existed.Count == 0 ? null
                    : resolve == Autodesk.Civil.StyleConflictResolverType.Ignore ? "Styles already in this drawing were kept as they were (conflict: ignore)."
                    : resolve == Autodesk.Civil.StyleConflictResolverType.Rename ? "Styles already here were kept; the imported ones got new names." : "Styles already here were replaced.",
            };
        }

        // export: check now, write after the batch commits (a dry run writes nothing)
        foreach (Document d in AcApp.DocumentManager)
            if (SameName(d.Name, file)) throw new ArgumentException($"style_transfer: {file} is open in Civil 3D; close it first.");
        var src = Styles.Collection(c.Civ, kind);
        var exportIds = new ObjectIdCollection();
        foreach (var n in names)
        {
            try { exportIds.Add(src[n]); }
            catch { throw new ArgumentException($"style_transfer: this drawing has no {kind} style '{n}'. Use list_styles."); }
        }
        c.AfterCommit.Add(() =>
        {
            using var side = new Database(false, true);
            side.ReadDwgFile(file, FileOpenMode.OpenForReadAndWriteNoShare, true, null);
            side.CloseInput(true);
            CivilStyles.StyleBase.ExportTo(exportIds, side, resolve);
            side.SaveAs(file, DwgVersion.Current);
            Audit.Write("style_transfer", new { direction, kind, file, names });
        });
        return new { direction, kind, file, styles = names, queued = true, note = "Written into the file after this batch commits." };
    }
}
