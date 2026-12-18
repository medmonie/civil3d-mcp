using System.Text;

namespace C3dMcpBridge;

/// <summary>CSV reading and writing (RFC 4180: quoted fields, doubled quotes, line breaks inside quotes).</summary>
internal static class Csv
{
    private const long MaxBytes = 32L * 1024 * 1024;

    /// <summary>A CSV file as rows of cells. The delimiter is guessed from the first line (comma, semicolon or tab)
    /// unless given. Empty trailing lines are dropped.</summary>
    public static List<List<string>> ReadFile(string path, string op, string? delimiter, int maxRows)
    {
        if (!File.Exists(path)) throw new ArgumentException($"{op}: file not found: {path}");
        if (new FileInfo(path).Length > MaxBytes) throw new ArgumentException($"{op}: {Path.GetFileName(path)} is larger than 32 MB.");
        string text = File.ReadAllText(path, Encoding.UTF8);   // detects a BOM; UTF-8 otherwise
        char sep = Delimiter(delimiter, text, op);
        var rows = Parse(text, sep);
        while (rows.Count > 0 && rows[^1].All(string.IsNullOrEmpty)) rows.RemoveAt(rows.Count - 1);
        if (rows.Count == 0) throw new ArgumentException($"{op}: {Path.GetFileName(path)} has no rows.");
        if (rows.Count > maxRows) throw new ArgumentException($"{op}: {Path.GetFileName(path)} has {rows.Count} rows; at most {maxRows} are read.");
        return rows;
    }

    internal static char Delimiter(string? given, string text, string op)
    {
        if (!string.IsNullOrEmpty(given))
        {
            if (SameName(given, "tab") || given == "\t") return '\t';
            if (given.Length == 1 && given is "," or ";" or "|") return given[0];
            throw new ArgumentException($"{op}: delimiter must be , ; | or tab.");
        }
        int end = text.IndexOfAny(new[] { '\r', '\n' });
        string first = end < 0 ? text : text.Substring(0, end);
        int commas = first.Count(ch => ch == ','), semis = first.Count(ch => ch == ';'), tabs = first.Count(ch => ch == '\t');
        return tabs > commas && tabs > semis ? '\t' : semis > commas ? ';' : ',';
    }

    internal static List<List<string>> Parse(string text, char sep)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false, any = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else cell.Append(ch);
                continue;
            }
            if (ch == '"' && cell.Length == 0) { quoted = true; any = true; }
            else if (ch == sep) { row.Add(cell.ToString()); cell.Clear(); any = true; }
            else if (ch == '\r' || ch == '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                rows.Add(row); row = new List<string>(); any = false;
            }
            else { cell.Append(ch); any = true; }
        }
        if (any || cell.Length > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }

    public static string Field(string value, char sep) =>
        value.IndexOfAny(new[] { sep, '"', '\r', '\n' }) >= 0 || value != value.Trim()
            ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;

    /// <summary>Write rows as CSV, UTF-8 with a BOM so Excel reads non-ASCII text (Arabic names) correctly.</summary>
    public static void WriteFile(string path, IEnumerable<IEnumerable<string>> rows, char sep)
    {
        using var w = new StreamWriter(path, false, new UTF8Encoding(true));
        foreach (var r in rows) w.Write(string.Join(sep.ToString(), r.Select(v => Field(v ?? "", sep))) + "\r\n");
    }
}
