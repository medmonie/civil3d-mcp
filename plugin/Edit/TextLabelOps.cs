using AcColors = Autodesk.AutoCAD.Colors;

namespace C3dMcpBridge;

/// <summary>
/// Changing existing annotation (v0.27): plain text (TEXT, MTEXT, block attributes) - content, height, rotation,
/// position, justification, style, width factor, oblique angle, MTEXT width / line spacing / background mask - and
/// Civil 3D labels - rotation, position, flip, reverse, pin, leader, style, layer, text overrides, reset.
/// </summary>
internal static class TextLabelOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["text_set"] = TextSet;
        ops["label_set"] = LabelSet;
    }

    /// <summary>The objects of 'handle' (one) or 'handles' (several).</summary>
    private static List<string> HandlesOf(JsonElement p, string op)
    {
        if (StrParam(p, "handle") is { Length: > 0 } one) return new List<string> { one };
        if (Has(p, "handles")) return StrList(p, "handles", 5000);
        throw new ArgumentException($"{op}: give 'handle' or 'handles'.");
    }

    // ---------------------------------------------------------------- text

    private static readonly string[] TextKeys =
    {
        "text", "height", "rotation_deg", "at", "style", "justify", "width_factor", "oblique_deg",
        "width", "line_spacing", "background_mask", "mask_scale", "mask_color",
    };

    private static object TextSet(EditContext c, JsonElement p)
    {
        if (!TextKeys.Any(k => Has(p, k)))
            throw new ArgumentException($"text_set: give at least one of {string.Join(", ", TextKeys)}.");
        string? text = StrParam(p, "text");
        double? height = PositiveParam(p, "height");
        double? rotation = DblParam(p, "rotation_deg") is double r ? Rad(r) : null;
        Point3d? at = OptPt(p, "at", "text_set at");
        ObjectId? style = StrParam(p, "style") is string sn ? c.Symbol(c.Db.TextStyleTableId, sn, "Text style") : null;
        AttachmentPoint? justify = StrParam(p, "justify") is string ? EnumParam(p, "justify", AttachmentPoint.BaseLeft) : null;
        double? widthFactor = PositiveParam(p, "width_factor");
        double? oblique = DblParam(p, "oblique_deg") is double ob
            ? (Math.Abs(ob) <= 85 ? Rad(ob) : throw new ArgumentException("text_set: oblique_deg must be from -85 to 85."))
            : null;
        var handles = HandlesOf(p, "text_set");
        if (handles.Count > 1 && (text != null || at != null))
            c.Warn("text_set: 'text' and 'at' are applied to every object in 'handles'.");

        var rows = new List<object>();
        foreach (var h in handles)
        {
            var obj = c.Tr.GetObject(IdFromHandle(c.Db, h), OpenMode.ForWrite);
            var changed = new List<string>();
            switch (obj)
            {
                case DBText t:   // TEXT and block attributes (AttributeReference / AttributeDefinition)
                {
                    if (Has(p, "width") || Has(p, "line_spacing") || Has(p, "background_mask") || Has(p, "mask_scale") || Has(p, "mask_color"))
                        throw new ArgumentException($"text_set: {h} is single-line TEXT; width, line_spacing and background_mask are for MTEXT.");
                    if (text != null) { t.TextString = text; changed.Add("text"); }
                    if (height != null) { t.Height = height.Value; changed.Add("height"); }
                    if (rotation != null) { t.Rotation = rotation.Value; changed.Add("rotation"); }
                    if (style != null) { t.TextStyleId = style.Value; changed.Add("style"); }
                    if (widthFactor != null) { t.WidthFactor = widthFactor.Value; changed.Add("width factor"); }
                    if (oblique != null) { t.Oblique = oblique.Value; changed.Add("oblique"); }
                    // The visible anchor: Position for left-justified text, AlignmentPoint for every other justification.
                    Point3d anchor = t.Justify == AttachmentPoint.BaseLeft ? t.Position : t.AlignmentPoint;
                    if (justify != null)
                    {
                        if (justify is AttachmentPoint.BaseAlign or AttachmentPoint.BaseFit)
                            throw new ArgumentException("text_set: justify Align / Fit need two points; use BaseLeft, MiddleCenter, TopRight, ...");
                        t.Justify = justify.Value;
                        changed.Add("justification");
                    }
                    if (at != null) { anchor = at.Value; changed.Add("position"); }
                    if (justify != null || at != null)
                    {
                        if (t.Justify == AttachmentPoint.BaseLeft) t.Position = anchor; else t.AlignmentPoint = anchor;
                        t.AdjustAlignment(c.Db);
                    }
                    rows.Add(new { handle = h, type = DxfOrName(t.ObjectId), changed, rotationDeg = Deg(t.Rotation), at = P3(anchor) });
                    break;
                }
                case MText mt:
                {
                    if (oblique != null || widthFactor != null)
                        throw new ArgumentException($"text_set: {h} is MTEXT; width_factor and oblique_deg are for single-line TEXT (MTEXT takes them as inline formatting).");
                    if (text != null) { mt.Contents = text; changed.Add("text"); }
                    if (height != null) { mt.TextHeight = height.Value; changed.Add("height"); }
                    if (rotation != null) { mt.Rotation = rotation.Value; changed.Add("rotation"); }
                    if (style != null) { mt.TextStyleId = style.Value; changed.Add("style"); }
                    if (justify != null)
                    {
                        if (justify.Value.ToString().StartsWith("Base"))
                            throw new ArgumentException("text_set: MTEXT justification is TopLeft, TopCenter, TopRight, MiddleLeft, MiddleCenter, MiddleRight, BottomLeft, BottomCenter or BottomRight.");
                        mt.Attachment = justify.Value;   // keeps Location: the text moves around its insertion point
                        changed.Add("justification");
                    }
                    if (at != null) { mt.Location = at.Value; changed.Add("position"); }
                    if (DblParam(p, "width") is double w)
                    {
                        if (w < 0) throw new ArgumentException("text_set: width must be 0 (no wrapping) or positive.");
                        mt.Width = w; changed.Add("width");
                    }
                    if (PositiveParam(p, "line_spacing") is double ls)
                    {
                        if (ls < 0.25 || ls > 4) throw new ArgumentException("text_set: line_spacing is a factor from 0.25 to 4.");
                        mt.LineSpacingFactor = ls; changed.Add("line spacing");
                    }
                    if (BoolParam(p, "background_mask") is bool mask) { mt.BackgroundFill = mask; changed.Add("background mask"); }
                    if (PositiveParam(p, "mask_scale") is double ms)
                    {
                        if (ms < 1 || ms > 5) throw new ArgumentException("text_set: mask_scale (border offset factor) is from 1 to 5.");
                        mt.BackgroundScaleFactor = ms; changed.Add("mask scale");
                    }
                    if (TextOrNull(p, "mask_color") is string mc && SameName(mc, "background"))
                    {
                        mt.UseBackgroundColor = true; changed.Add("mask colour");
                    }
                    else if (Has(p, "mask_color"))
                    {
                        int aci = WholeParam(p, "mask_color", 0, 1, 255);
                        mt.UseBackgroundColor = false;
                        mt.BackgroundFillColor = AcColors.Color.FromColorIndex(AcColors.ColorMethod.ByAci, (short)aci);
                        changed.Add("mask colour");
                    }
                    rows.Add(new { handle = h, type = "MTEXT", changed, rotationDeg = Deg(mt.Rotation), at = P3(mt.Location) });
                    break;
                }
                default:
                    throw new ArgumentException($"text_set: {h} ({DxfOrName(obj.ObjectId)}) is not TEXT, MTEXT or a block attribute. Civil 3D labels: use label_set.");
            }
        }
        return new { updated = rows.Count, objects = rows };
    }

    // ---------------------------------------------------------------- Civil 3D labels

    private static readonly string[] LabelKeys =
    {
        "rotation_deg", "location", "flipped", "reversed", "pinned", "leader_visible", "style", "layer", "texts",
        "clear_overrides", "reset",
    };

    /// <summary>The text components of a label's style, by name (case-insensitive).</summary>
    private static Dictionary<string, ObjectId> TextComponents(Transaction tr, CivilDb.Label label)
    {
        var map = new Dictionary<string, ObjectId>(StringComparer.OrdinalIgnoreCase);
        foreach (ObjectId id in label.GetTextComponentIds())
            if (Styles.ComponentName(tr.GetObject(id, OpenMode.ForRead)) is string n && !map.ContainsKey(n)) map[n] = id;
        return map;
    }

    private static object LabelSet(EditContext c, JsonElement p)
    {
        if (!LabelKeys.Any(k => Has(p, k)))
            throw new ArgumentException($"label_set: give at least one of {string.Join(", ", LabelKeys)}.");
        string reset = Has(p, "reset") ? Choice(p, "reset", "", "all", "location", "properties") : "";
        if (BoolParam(p, "pinned") == true && Has(p, "location"))
            throw new ArgumentException("label_set: pinned: true puts a label back on its anchor, so it cannot be combined with location. Move it, or pin it.");
        var texts = ArrParam(p, "texts", 50);
        var rows = new List<object>();
        foreach (var h in HandlesOf(p, "label_set"))
        {
            var obj = c.Tr.GetObject(IdFromHandle(c.Db, h), OpenMode.ForWrite);
            if (obj is not CivilDb.Label label)
                throw new ArgumentException($"label_set: {h} ({DxfOrName(obj.ObjectId)}) is not a single Civil 3D label. " +
                    "Labels placed as a group along an alignment or profile (station labels) are changed through their label set or style, or one by one with label_group_member_set.");
            var changed = new List<string>();
            // Reset first, so the other parameters apply on top of the reset state.
            switch (reset)
            {
                case "all": label.Reset(); changed.Add("reset"); break;
                case "location": label.ResetLocation(); changed.Add("reset location"); break;
                case "properties": label.ResetProperties(); changed.Add("reset properties"); break;
            }
            if (StrParam(p, "style") is string style)
            {
                try { label.StyleName = style; }
                catch (Exception ex) { throw new ArgumentException($"label_set: style '{style}' is not a style of this label's type ({ex.Message}). Use list_styles."); }
                changed.Add("style");
            }
            if (StrParam(p, "layer") is string) { label.LayerId = c.Layer(p); changed.Add("layer"); }
            // Each label type supports its own subset of these (a station-offset label cannot be flipped, for one):
            // an unsupported property is skipped with a warning instead of rolling back the whole batch.
            var unsupported = new List<string>();
            void Try(string what, Action set)
            {
                try { set(); changed.Add(what); }
                catch (Exception ex) when (ex.Message.Contains("support", StringComparison.OrdinalIgnoreCase))
                {
                    unsupported.Add(what);
                    c.Warn($"label_set: {h} ({label.GetType().Name}) does not support '{what}'; skipped.");
                }
            }
            if (DblParam(p, "rotation_deg") is double rd)
                Try("rotation", () =>
                {
                    double before = label.RotationAngle;
                    label.RotationAngle = Rad(rd);
                    if (Math.Abs(label.RotationAngle - before) < 1e-9 && Math.Abs(Rad(rd) - before) > 1e-9)
                        c.Warn($"label_set: {h} kept its rotation; its style fixes the orientation (e.g. 'rotate with object' or view).");
                });
            if (BoolParam(p, "flipped") is bool fl) Try("flipped", () => label.Flipped = fl);
            if (BoolParam(p, "reversed") is bool rv) Try("reversed", () => label.Reversed = rv);
            // Pinning puts a label back on its anchor, and a pinned label cannot be moved (live probe 0.27): unpin before
            // moving, pin after; location together with pinned: true is refused before the loop.
            bool? pin = BoolParam(p, "pinned");
            if (pin == false) Try("pinned", () => label.Pinned = false);
            if (OptPt(p, "location", "label_set location") is Point3d loc)
            {
                bool isPinned = false;
                try { isPinned = label.Pinned; } catch { }
                if (isPinned) throw new ArgumentException($"label_set: {h} is pinned (fixed on its anchor); add pinned: false to move it.");
                Try("location", () =>
                {
                    label.LabelLocation = loc;
                    var now = label.LabelLocation;
                    if (Math.Abs(now.X - loc.X) > 1e-6 || Math.Abs(now.Y - loc.Y) > 1e-6)
                        c.Warn($"label_set: {h} stays at {R3(now.X)}, {R3(now.Y)}: its style or its anchor fixes where it sits.");
                });
            }
            if (pin == true) Try("pinned", () => label.Pinned = true);
            if (BoolParam(p, "leader_visible") is bool lv)
                Try("leader", () => label.LeaderVisibility = lv ? Autodesk.Civil.LeaderVisibilityType.FromLabelStyle : Autodesk.Civil.LeaderVisibilityType.AlwaysHide);
            if (BoolParam(p, "clear_overrides") ?? false) { label.ClearAllTextComponentOverrides(); changed.Add("overrides cleared"); }
            if (texts.Count > 0)
            {
                var comps = TextComponents(c.Tr, label);
                foreach (var t in texts)
                {
                    string comp = NeedStr(t, "component");
                    if (!comps.TryGetValue(comp, out var cid))
                        throw new ArgumentException($"label_set: label {h} has no text component '{comp}'. Its components: {string.Join(", ", comps.Keys)}.");
                    string? value = StrParam(t, "text");
                    if (value == null) throw new ArgumentException("label_set: each item of 'texts' needs component and text (\"\" removes the override).");
                    if (value.Length == 0)
                    {
                        // An empty override string removes it (Civil 3D shows the style's contents again).
                        label.SetTextComponentOverride(cid, "");
                    }
                    else if (StrParam(t, "justify") is string j)
                        label.SetTextComponentOverride(cid, value, EnumParam(t, "justify", Autodesk.Civil.TextJustificationType.Left));
                    else
                        label.SetTextComponentOverride(cid, value);
                    changed.Add($"text '{comp}'");
                }
            }
            if (changed.Count == 0 && unsupported.Count > 0 && texts.Count == 0 && !(BoolParam(p, "clear_overrides") ?? false))
                throw new ArgumentException($"label_set: {h} ({label.GetType().Name}) supports none of: {string.Join(", ", unsupported)}.");
            rows.Add(new
            {
                handle = h, type = label.GetType().Name, changed, notSupported = unsupported.Count > 0 ? unsupported : null,
                rotationDeg = Safe(() => Deg(label.RotationAngle)), location = Safe(() => P3(label.LabelLocation)),
                components = Safe(() => TextComponents(c.Tr, label).Keys.ToList()),
            });
        }
        return new { updated = rows.Count, labels = rows };
    }
}
