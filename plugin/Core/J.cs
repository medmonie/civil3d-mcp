namespace C3dMcpBridge;

/// <summary>Reading request parameters from JSON. Every accessor validates; nothing here touches Civil 3D.</summary>
internal static class J
{
    // Coordinate sanity limits: anything beyond them is a unit mix-up or a typo, not a real site.
    private const double MaxXY = 1e8, MaxZ = 1e5;

    /// <summary>The value of a parameter that is present and not null.</summary>
    private static bool TryGet(JsonElement p, string name, out JsonElement value)
    {
        value = default;
        return p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out value)
            && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);
    }

    public static bool Has(JsonElement p, string name) => TryGet(p, name, out _);

    /// <summary>A JSON value as text: strings as they are, null as "", anything else as written (150 -> "150").</summary>
    public static string Text(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString() ?? "",
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        _ => e.GetRawText(),
    };

    // ---------------------------------------------------------------- text

    /// <summary>
    /// An optional text parameter: absent or null -> null; a number, true/false, a list or an object is refused. Until
    /// 0.28.0 such a value counted as absent, so "layer": 5 drew on the current layer and reported success.
    /// </summary>
    public static string? StrParam(JsonElement p, string name)
    {
        if (!TryGet(p, name, out var v)) return null;
        return v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : throw new ArgumentException($"'{name}' must be text (got {Kind(v)}).");
    }

    /// <summary>For the few parameters that take text OR another kind of value (a page number, a colour index): the
    /// text when it is text, otherwise null so the caller reads it the other way.</summary>
    public static string? TextOrNull(JsonElement p, string name) =>
        TryGet(p, name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string Kind(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Number => "a number",
        JsonValueKind.True or JsonValueKind.False => "true/false",
        JsonValueKind.Array => "a list",
        JsonValueKind.Object => "an object",
        _ => "text",
    };

    public static string NeedStr(JsonElement p, string name) =>
        StrParam(p, name) is { Length: > 0 } s ? s : throw new ArgumentException($"Missing text parameter '{name}'.");

    /// <summary>A size given either as a number (150) or as text ("150"); "" when absent.</summary>
    public static string SizeParam(JsonElement p, string name) =>
        TryGet(p, name, out var v) && v.ValueKind is JsonValueKind.Number or JsonValueKind.String ? Text(v) : "";

    /// <summary>One of a fixed set of words (case-insensitive); returns it in lower case.</summary>
    public static string Choice(JsonElement p, string name, string dflt, params string[] allowed)
    {
        string value = (StrParam(p, name) ?? dflt).ToLowerInvariant();
        return allowed.Contains(value) ? value : throw new ArgumentException($"'{name}' must be one of: {string.Join(", ", allowed)}.");
    }

    /// <summary>An enum member by name (case-insensitive); numbers are not accepted.</summary>
    public static T EnumParam<T>(JsonElement p, string name, T dflt) where T : struct, Enum
    {
        if (StrParam(p, name) is not string s) return dflt;
        return Enum.TryParse<T>(s, true, out var value) && !int.TryParse(s, out _)
            ? value
            : throw new ArgumentException($"'{name}' must be one of: {string.Join(", ", Enum.GetNames<T>())}.");
    }

    // ---------------------------------------------------------------- numbers and flags

    /// <summary>An optional whole number for reads (a limit, a count): absent -> dflt, clamped to min..max. A value that is
    /// not a number is refused; until 0.28.0 "limit": "50" silently meant the default.</summary>
    public static int IntParam(JsonElement p, string name, int dflt, int min, int max)
    {
        if (!TryGet(p, name, out var v)) return dflt;
        if (v.ValueKind != JsonValueKind.Number) throw new ArgumentException($"'{name}' must be a whole number (got {Kind(v)}).");
        // A fraction (2.5) or a number beyond int (1e10) used to fall back to the default without a word: "limit": 1e10
        // returned 100 rows, not the most allowed. Fractions are refused; anything else is clamped like a whole number.
        if (!v.TryGetDouble(out var d) || double.IsNaN(d) || d != Math.Floor(d))
            throw new ArgumentException($"'{name}' must be a whole number.");
        return d <= min ? min : d >= max ? max : (int)d;
    }

    /// <summary>
    /// An optional whole number that an edit WRITES into the drawing (a count, a precision, a colour index): absent ->
    /// dflt; text, a fraction or a value outside min..max is refused. IntParam would clamp it or fall back to the
    /// default without a word, and the drawing would then hold a value nobody asked for.
    /// </summary>
    public static int WholeParam(JsonElement p, string name, int dflt, int min, int max)
    {
        if (!TryGet(p, name, out var v)) return dflt;
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out var d) || d != Math.Floor(d) || d < min || d > max)
            throw new ArgumentException($"'{name}' must be a whole number from {min} to {max}.");
        return (int)d;
    }

    /// <summary>
    /// An optional 0-based index that selects WHICH object an edit touches: absent -> dflt; anything that is not a whole
    /// number in 0..max is refused. Unlike IntParam it never clamps and never falls back to the default on a bad value,
    /// because a silently changed index edits the wrong object.
    /// </summary>
    public static int IndexParam(JsonElement p, string name, int dflt, int max)
    {
        if (!TryGet(p, name, out var v)) return dflt;
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out var d) || d != Math.Floor(d) || d < int.MinValue || d > int.MaxValue)
            throw new ArgumentException($"'{name}' must be a whole number.");
        int n = (int)d;
        return n >= 0 && n <= max ? n : throw new ArgumentException($"'{name}' must be from 0 to {max}; got {n}.");
    }

    public static int NeedIndex(JsonElement p, string name, int max) =>
        Has(p, name) ? IndexParam(p, name, 0, max) : throw new ArgumentException($"Missing whole-number parameter '{name}'.");

    public static double Number(JsonElement v, string what)
    {
        if (v.ValueKind != JsonValueKind.Number) throw new ArgumentException($"{what} must be a number.");
        double d = v.GetDouble();
        return double.IsFinite(d) ? d : throw new ArgumentException($"{what} is not a finite number.");
    }

    public static double? DblParam(JsonElement p, string name) =>
        TryGet(p, name, out var v) ? Number(v, $"Parameter '{name}'") : null;

    public static double NeedDbl(JsonElement p, string name) =>
        DblParam(p, name) ?? throw new ArgumentException($"Missing numeric parameter '{name}'.");

    /// <summary>An optional number that must be greater than zero when given.</summary>
    public static double? PositiveParam(JsonElement p, string name) =>
        DblParam(p, name) is double d ? (d > 0 ? d : throw new ArgumentException($"'{name}' must be positive.")) : null;

    public static double NeedPositive(JsonElement p, string name) =>
        PositiveParam(p, name) ?? throw new ArgumentException($"Missing numeric parameter '{name}'.");

    public static bool? BoolParam(JsonElement p, string name)
    {
        if (!TryGet(p, name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new ArgumentException($"Parameter '{name}' must be true or false."),
        };
    }

    // ---------------------------------------------------------------- lists

    public static List<JsonElement> ArrParam(JsonElement p, string name, int max)
    {
        if (!TryGet(p, name, out var v)) return new List<JsonElement>();
        if (v.ValueKind != JsonValueKind.Array) throw new ArgumentException($"Parameter '{name}' must be a list.");
        if (v.GetArrayLength() > max) throw new ArgumentException($"'{name}' has {v.GetArrayLength()} items; the limit is {max} per call.");
        return v.EnumerateArray().ToList();
    }

    public static List<JsonElement> NeedArr(JsonElement p, string name, int max)
    {
        var a = ArrParam(p, name, max);
        return a.Count > 0 ? a : throw new ArgumentException($"'{name}' must be a non-empty list.");
    }

    public static List<string> StrList(JsonElement p, string name, int max) => NeedArr(p, name, max).Select(Text).ToList();

    /// <summary>An optional list of names as a case-insensitive set (empty when absent). Numbers are taken as written.</summary>
    public static HashSet<string> NameSet(JsonElement p, string name, int max) =>
        ArrParam(p, name, max).Select(Text).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>A full path given in 'name' (checked BEFORE Path.GetFullPath, which would otherwise resolve a relative
    /// path against Civil 3D's current folder), allowed by FilePolicy for reading, or for writing when 'write' is set.</summary>
    public static string NeedFullPath(JsonElement p, string name, string op, bool write = false)
    {
        string path = NeedStr(p, name);
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException($"{op}: '{name}' must be a full path such as C:\\Projects\\file.");
        return write ? FilePolicy.Write(path, op) : FilePolicy.Read(path, op);
    }

    /// <summary>An optional list of numbers (empty when absent).</summary>
    public static List<double> NumList(JsonElement p, string name, int max) =>
        ArrParam(p, name, max).Select((e, i) => Number(e, $"'{name}' item {i + 1}")).ToList();

    // ---------------------------------------------------------------- points

    /// <summary>Rejects implausible magnitudes (unit mix-ups, typos).</summary>
    public static Point3d CheckedPoint(double x, double y, double z, string what) =>
        Math.Abs(x) <= MaxXY && Math.Abs(y) <= MaxXY && Math.Abs(z) <= MaxZ
            ? new Point3d(x, y, z)
            : throw new ArgumentException($"{what} has implausible coordinates ({x}, {y}, {z}).");

    /// <summary>[x, y] or [x, y, z].</summary>
    public static Point3d Pt(JsonElement e, string what, double defaultZ = 0.0)
    {
        if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() is < 2 or > 3)
            throw new ArgumentException($"{what} must be [x, y] or [x, y, z].");
        var c = e.EnumerateArray().Select(v => Number(v, what)).ToArray();
        return CheckedPoint(c[0], c[1], c.Length == 3 ? c[2] : defaultZ, what);
    }

    public static Point3d NeedPt(JsonElement p, string name, string what, double defaultZ = 0.0) =>
        TryGet(p, name, out var v) ? Pt(v, what, defaultZ) : throw new ArgumentException($"{what}: missing '{name}'.");

    public static Point3d? OptPt(JsonElement p, string name, string what) =>
        TryGet(p, name, out var v) ? Pt(v, what) : null;

    /// <summary>A list of points taken from a JSON array value.</summary>
    public static List<Point3d> Points(JsonElement array, string what, int min)
    {
        if (array.ValueKind != JsonValueKind.Array) throw new ArgumentException($"{what} must be a list of points.");
        var pts = array.EnumerateArray().Select((e, i) => Pt(e, $"{what} point {i + 1}")).ToList();
        return pts.Count >= min ? pts : throw new ArgumentException($"{what}: at least {min} points are needed.");
    }

    public static List<Point3d> PtList(JsonElement p, string name, string what, int min, int max)
    {
        NeedArr(p, name, max);   // presence and size limit
        return Points(p.GetProperty(name), what, min);
    }

    /// <summary>The displacement given by dx / dy / dz (each defaults to 0).</summary>
    public static Vector3d Displacement(JsonElement p) =>
        new(DblParam(p, "dx") ?? 0, DblParam(p, "dy") ?? 0, DblParam(p, "dz") ?? 0);
}
