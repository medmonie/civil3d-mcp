namespace C3dMcpBridge;

/// <summary>
/// Temporary system variable changes that stay quiet. BACKGROUNDPLOT and FILEDIA are in AutoCAD's default SYSVARMONITOR
/// list, so every change of them prints "System Variable Changed" (and can raise a balloon). These helpers change a
/// variable only when its value differs, and put back only what they changed.
/// </summary>
internal static class Sysvars
{
    /// <summary>Set name to value if it differs; returns the old value to pass to Restore, or null when nothing changed.</summary>
    public static object? Set(string name, object value)
    {
        object old;
        try { old = CoreApp.GetSystemVariable(name); } catch { return null; }
        if (Same(old, value)) return null;
        CoreApp.SetSystemVariable(name, value);
        return old;
    }

    /// <summary>Put back a value that Set changed (null: nothing to do). Never throws.</summary>
    public static void Restore(string name, object? old)
    {
        if (old == null) return;
        try { if (!Same(CoreApp.GetSystemVariable(name), old)) CoreApp.SetSystemVariable(name, old); } catch { /* keep going */ }
    }

    private static bool Same(object a, object b) =>
        string.Equals(Convert.ToString(a, System.Globalization.CultureInfo.InvariantCulture),
                      Convert.ToString(b, System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
}
