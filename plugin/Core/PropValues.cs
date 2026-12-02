using System.Reflection;
using System.Text;
using AcColors = Autodesk.AutoCAD.Colors;

namespace C3dMcpBridge;

/// <summary>
/// Converting property values between JSON and AutoCAD / Civil 3D types (colours, lineweights, transparency, enums),
/// and walking Civil 3D style objects by property path ("bottom_axis.major_tick_style.interval"). Used by style_set,
/// style_display_set, get_style, entity_set and the display operations.
/// </summary>
internal static class PropValues
{
    // ---------------------------------------------------------------- names

    /// <summary>"MajorTickStyle" -> "major_tick_style".</summary>
    public static string Snake(string pascal)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < pascal.Length; i++)
        {
            char ch = pascal[i];
            if (char.IsUpper(ch) && i > 0 && (char.IsLower(pascal[i - 1]) || (i + 1 < pascal.Length && char.IsLower(pascal[i + 1])) || char.IsDigit(pascal[i - 1])))
                sb.Append('_');
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    /// <summary>Names compared without case and underscores ("major_tick_style" == "MajorTickStyle").</summary>
    public static bool Loose(string a, string b) =>
        string.Equals(a.Replace("_", ""), b.Replace("_", ""), StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- colour

    /// <summary>A colour from an AutoCAD colour index (1-255) or "bylayer" / "byblock".</summary>
    public static AcColors.Color Color(JsonElement v, string what)
    {
        if (v.ValueKind == JsonValueKind.String)
        {
            string s = v.GetString() ?? "";
            if (SameName(s, "bylayer")) return AcColors.Color.FromColorIndex(AcColors.ColorMethod.ByLayer, 256);
            if (SameName(s, "byblock")) return AcColors.Color.FromColorIndex(AcColors.ColorMethod.ByBlock, 0);
            if (int.TryParse(s, out int n2) && n2 is >= 1 and <= 255) return AcColors.Color.FromColorIndex(AcColors.ColorMethod.ByAci, (short)n2);
        }
        else if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) && n is >= 1 and <= 255)
            return AcColors.Color.FromColorIndex(AcColors.ColorMethod.ByAci, (short)n);
        throw new ArgumentException($"{what} must be an AutoCAD colour index 1-255, \"bylayer\" or \"byblock\".");
    }

    public static object? ColorOut(AcColors.Color? c)
    {
        if (c == null) return null;
        try
        {
            if (c.IsByLayer) return "ByLayer";
            if (c.IsByBlock) return "ByBlock";
            if (c.IsByAci) return (int)c.ColorIndex;
            return $"rgb({c.Red},{c.Green},{c.Blue})";
        }
        catch { return null; }
    }

    // ---------------------------------------------------------------- lineweight

    /// <summary>A lineweight in mm (0.35), or "bylayer" / "byblock" / "default". Rounded to the nearest AutoCAD value.</summary>
    public static LineWeight LineWeight(JsonElement v, string what)
    {
        if (v.ValueKind == JsonValueKind.String)
        {
            string s = v.GetString() ?? "";
            if (SameName(s, "bylayer")) return Autodesk.AutoCAD.DatabaseServices.LineWeight.ByLayer;
            if (SameName(s, "byblock")) return Autodesk.AutoCAD.DatabaseServices.LineWeight.ByBlock;
            if (SameName(s, "default")) return Autodesk.AutoCAD.DatabaseServices.LineWeight.ByLineWeightDefault;
            if (!double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
                throw new ArgumentException($"{what} must be in mm (e.g. 0.35), \"bylayer\", \"byblock\" or \"default\".");
        }
        double mm = v.ValueKind == JsonValueKind.Number ? v.GetDouble()
            : double.Parse(v.GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        if (mm < 0 || mm > 2.11) throw new ArgumentException($"{what}: {mm} mm is outside AutoCAD's lineweights (0 to 2.11 mm).");
        int hundredths = (int)Math.Round(mm * 100);
        var weights = Enum.GetValues<LineWeight>().Where(w => (int)w >= 0).ToList();
        return weights.OrderBy(w => Math.Abs((int)w - hundredths)).First();
    }

    public static object LineWeightOut(LineWeight w) => (int)w switch
    {
        -1 => "ByLayer",
        -2 => "ByBlock",
        -3 => "Default",
        int n => Math.Round(n / 100.0, 2),
    };

    // ---------------------------------------------------------------- transparency

    /// <summary>Transparency in percent (0 = opaque, 90 = most AutoCAD allows), or "bylayer" / "byblock".</summary>
    public static AcColors.Transparency Transparency(JsonElement v, string what)
    {
        if (v.ValueKind == JsonValueKind.String)
        {
            string s = v.GetString() ?? "";
            if (SameName(s, "bylayer")) return new AcColors.Transparency(AcColors.TransparencyMethod.ByLayer);
            if (SameName(s, "byblock")) return new AcColors.Transparency(AcColors.TransparencyMethod.ByBlock);
        }
        double pct = J.Number(v, what);
        if (pct < 0 || pct > 90) throw new ArgumentException($"{what} is a percentage from 0 (opaque) to 90.");
        return new AcColors.Transparency((byte)Math.Round(255 * (100 - pct) / 100.0));
    }

    public static object TransparencyOut(AcColors.Transparency t)
    {
        try
        {
            if (t.IsByLayer) return "ByLayer";
            if (t.IsByBlock) return "ByBlock";
            return Math.Round(100 - t.Alpha * 100.0 / 255, 0);
        }
        catch { return "?"; }
    }

    // ---------------------------------------------------------------- generic conversion

    /// <summary>A JSON value converted to a property's type: number, flag, text, enum member, colour.</summary>
    public static object? To(Type type, JsonElement v, string what)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        if (t == typeof(double)) return J.Number(v, what);
        if (t == typeof(float)) return (float)J.Number(v, what);
        if (t == typeof(int) || t == typeof(short) || t == typeof(long))
        {
            double d = J.Number(v, what);
            if (d != Math.Floor(d)) throw new ArgumentException($"{what} must be a whole number.");
            return System.Convert.ChangeType(d, t, System.Globalization.CultureInfo.InvariantCulture);
        }
        if (t == typeof(bool))
            return v.ValueKind switch
            {
                JsonValueKind.True => true, JsonValueKind.False => false,
                _ => throw new ArgumentException($"{what} must be true or false."),
            };
        if (t == typeof(string)) return v.ValueKind == JsonValueKind.String ? v.GetString() : throw new ArgumentException($"{what} must be text.");
        if (t == typeof(AcColors.Color)) return Color(v, what);
        if (t == typeof(LineWeight)) return LineWeight(v, what);
        if (t.IsEnum)
        {
            string s = v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : throw new ArgumentException($"{what} must be one of: {string.Join(", ", Enum.GetNames(t))}.");
            foreach (var n in Enum.GetNames(t)) if (Loose(n, s)) return Enum.Parse(t, n);
            throw new ArgumentException($"{what} must be one of: {string.Join(", ", Enum.GetNames(t))}.");
        }
        throw new ArgumentException($"{what}: values of type {t.Name} cannot be set here.");
    }

    /// <summary>A property value for a reply.</summary>
    public static object? Out(object? value) => value switch
    {
        null => null,
        double d => double.IsFinite(d) ? Math.Round(d, 6) : d.ToString(),
        float f => Math.Round(f, 6),
        AcColors.Color c => ColorOut(c),
        LineWeight w => LineWeightOut(w),
        Enum e => e.ToString(),
        bool or string or int or short or long => value,
        _ => value.ToString(),
    };

    // ---------------------------------------------------------------- property paths on Civil 3D style objects

    private static readonly HashSet<string> SkipProps = new(StringComparer.Ordinal)
    {
        "Name", "CreateBy", "ModifiedBy", "DateCreated", "DateModified", "IsUsed", "Handle", "ObjectId", "OwnerId",
        "Database", "IsReadEnabled", "IsWriteEnabled", "IsNotifyEnabled", "IsModified", "IsErased", "UnmanagedObject",
        "AutoDelete", "IsDisposed", "ParentLabelStyleId", "ChildrenCount", "Item", "Count", "ExtensionDictionary",
        "ClassID", "XData", "AcadObject", "MergeStyle", "Drawable", "Bounds", "IsAProxy", "IsPersistent", "HasSaveVersionOverride",
    };

    private static bool IsLeafType(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        return t.IsPrimitive || t == typeof(string) || t.IsEnum || t == typeof(double) || t == typeof(AcColors.Color) || t == typeof(LineWeight);
    }

    /// <summary>Civil 3D wrapper objects inside a style (axis styles, contour style, label style property groups).</summary>
    private static bool IsCivilWrapper(Type t) =>
        t.IsClass && t != typeof(string) && (t.Namespace ?? "").StartsWith("Autodesk.Civil", StringComparison.Ordinal)
        && !typeof(DBObject).IsAssignableFrom(t);

    /// <summary>A Civil 3D Property&lt;T&gt; wrapper (PropertyDouble, PropertyString, PropertyEnum...) is set through its Value.</summary>
    private static PropertyInfo? ValueOf(Type t) =>
        t.Name.StartsWith("Property", StringComparison.Ordinal) ? t.GetProperty("Value", BindingFlags.Public | BindingFlags.Instance) : null;

    private static IEnumerable<PropertyInfo> Props(Type t) =>
        t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
         .Where(pi => pi.GetIndexParameters().Length == 0 && pi.CanRead && !SkipProps.Contains(pi.Name)
                      && (pi.DeclaringType?.Namespace ?? "").StartsWith("Autodesk.Civil", StringComparison.Ordinal))
         .GroupBy(pi => pi.Name).Select(g => g.First());

    /// <summary>One settable value found under a style: its path, the object that holds it and the property.</summary>
    public sealed record Leaf(string Path, object Owner, PropertyInfo Prop);

    /// <summary>Every settable leaf under 'root', depth-first, up to 'max' (paths in snake_case).</summary>
    public static List<Leaf> Leaves(object root, int maxDepth = 5, int max = 3000)
    {
        var list = new List<Leaf>();
        void Walk(object obj, string prefix, int depth)
        {
            if (list.Count >= max) return;
            foreach (var pi in Props(obj.GetType()))
            {
                if (list.Count >= max) return;
                string path = prefix.Length == 0 ? Snake(pi.Name) : prefix + "." + Snake(pi.Name);
                Type pt = pi.PropertyType;
                if (IsLeafType(pt))
                {
                    if (pi.CanWrite && pi.SetMethod?.IsPublic == true) list.Add(new Leaf(path, obj, pi));
                    continue;
                }
                if (depth >= maxDepth || !IsCivilWrapper(pt)) continue;
                object? child;
                try { child = pi.GetValue(obj); } catch { continue; }
                if (child == null) continue;
                if (ValueOf(pt) is PropertyInfo vp && IsLeafType(vp.PropertyType))
                {
                    if (vp.CanWrite) list.Add(new Leaf(path, child, vp));
                    continue;
                }
                Walk(child, path, depth + 1);
            }
        }
        Walk(root, "", 0);
        return list;
    }

    /// <summary>The leaf at 'path' (snake_case or PascalCase segments) under 'root'.</summary>
    public static Leaf Find(object root, string path)
    {
        var segs = path.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
        if (segs.Length == 0) throw new ArgumentException("Empty property path.");
        object obj = root;
        string walked = "";
        for (int i = 0; i < segs.Length; i++)
        {
            var pi = Props(obj.GetType()).FirstOrDefault(x => Loose(x.Name, segs[i]))
                     ?? throw new ArgumentException($"'{path}': no property '{segs[i]}' under '{(walked.Length == 0 ? "the style" : walked)}'. " +
                                                    $"There: {string.Join(", ", Props(obj.GetType()).Select(x => Snake(x.Name)).Take(40))}.");
            walked = walked.Length == 0 ? Snake(pi.Name) : walked + "." + Snake(pi.Name);
            bool last = i == segs.Length - 1;
            if (IsLeafType(pi.PropertyType))
            {
                if (!last) throw new ArgumentException($"'{path}': '{walked}' is a value, not a group.");
                if (!pi.CanWrite || pi.SetMethod?.IsPublic != true) throw new ArgumentException($"'{walked}' is read only.");
                return new Leaf(walked, obj, pi);
            }
            if (!IsCivilWrapper(pi.PropertyType)) throw new ArgumentException($"'{walked}' ({pi.PropertyType.Name}) cannot be set here.");
            object child = pi.GetValue(obj) ?? throw new ArgumentException($"'{walked}' is empty on this style.");
            if (ValueOf(pi.PropertyType) is PropertyInfo vp && IsLeafType(vp.PropertyType))
            {
                if (!last) throw new ArgumentException($"'{path}': '{walked}' is a value, not a group.");
                if (!vp.CanWrite) throw new ArgumentException($"'{walked}' is read only.");
                return new Leaf(walked, child, vp);
            }
            if (last) throw new ArgumentException($"'{walked}' is a group; name one of its values: " +
                                                  string.Join(", ", Props(child.GetType()).Select(x => walked + "." + Snake(x.Name)).Take(40)) + ".");
            obj = child;
        }
        throw new ArgumentException($"'{path}' not found.");
    }

    public static object? Get(Leaf leaf)
    {
        try { return Out(leaf.Prop.GetValue(leaf.Owner)); }
        catch (TargetInvocationException ex) { return "error: " + (ex.InnerException?.Message ?? ex.Message); }
        catch (Exception ex) { return "error: " + ex.Message; }
    }

    /// <summary>Set a leaf from JSON; returns (before, after) for the reply.</summary>
    public static (object? before, object? after) Set(Leaf leaf, JsonElement value)
    {
        object? before = Get(leaf);
        object? v = To(leaf.Prop.PropertyType, value, leaf.Path);
        try { leaf.Prop.SetValue(leaf.Owner, v); }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            throw new ArgumentException($"{leaf.Path}: Civil 3D refused {Out(v)} ({ex.InnerException.Message}).");
        }
        return (before, Get(leaf));
    }
}
