using System.Collections;
using System.Reflection;

namespace C3dMcpBridge;

/// <summary>
/// shapefile_export / shapefile_import (0.31) through the AutoCAD Map 3D import / export API that ships inside Civil 3D
/// (Autodesk.Gis.Map.ImportExport: Exporter / Importer, the engine behind MAPEXPORT / MAPIMPORT, no dialog).
///
/// The Map API (ManagedMapApi.dll) is not one of the six DLLs the plugin is compiled against, so it is reached by
/// reflection at run time: the build needs nothing new, and a Civil 3D without Map gives a clear error instead of a
/// plug-in that fails to load. Both run after the batch commits (the Map engine runs its own transactions), so neither is
/// part of the batch's rollback: an import is undone with UNDO in Civil 3D. Shapefiles hold plain AutoCAD geometry
/// (points, polylines, polygons); export Civil 3D objects to polylines first (e.g. alignment_to_polyline).
/// </summary>
internal static class MapExchangeOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["shapefile_export"] = ShapefileExport;
        ops["shapefile_import"] = ShapefileImport;
    }

    // ---------------------------------------------------------------- export

    private static object ShapefileExport(EditContext c, JsonElement p)
    {
        const string op = "shapefile_export";
        string path = NeedFullPath(p, "path", op, write: true);
        if (!SameName(Path.GetExtension(path), ".shp")) throw new ArgumentException($"{op}: path must end in .shp.");
        DocumentOps.CheckWritable(p, op, path);
        string geometry = Choice(p, "geometry", "", "point", "line", "polygon");
        if (geometry.Length == 0) throw new ArgumentException($"{op}: give geometry: point, line or polygon (a shapefile holds one kind).");
        var ids = new ObjectIdCollection();
        if (Has(p, "handles"))
            foreach (var h in StrList(p, "handles", 200000))
            {
                var id = IdFromHandle(c.Db, h);
                if (c.Tr.GetObject(id, OpenMode.ForRead) is not Entity) throw new ArgumentException($"{op}: {h} is not a drawing entity.");
                ids.Add(id);
            }
        string? layers = Has(p, "layers") ? string.Join(",", StrList(p, "layers", 500)) : null;
        if (ids.Count > 0 && layers != null) throw new ArgumentException($"{op}: give handles or layers, not both.");
        MapApi.Require(op);   // fail the batch now when Map is not there

        c.AfterCommit.Add(() =>
        {
            var exporter = MapApi.Service("Exporter");
            MapApi.Call(exporter, "Init", "SHP", path);
            MapApi.Set(exporter, "ExportAll", ids.Count == 0);
            if (layers != null) MapApi.Set(exporter, "LayerFilter", layers);
            if (ids.Count > 0) MapApi.Call(exporter, "SetSelectionSet", ids);
            MapApi.Call(exporter, "SetStorageOptions", "FileOneEntityType",
                        geometry switch { "point" => "Point", "line" => "Polyline", _ => "Polygon" }, "");
            if (geometry == "polygon") MapApi.TrySet(exporter, "ClosedPolylinesAsPolygons", true);
            var result = MapApi.Call(exporter, "Export", true);
            Audit.Write(op, new { path, geometry, layers, objects = ids.Count, result = MapApi.Describe(result) });
            if (!File.Exists(path)) throw new InvalidOperationException($"{op}: the Map exporter finished but {path} was not written ({MapApi.DescribeText(result)}).");
        });
        return new
        {
            queued = true, path, geometry, scope = ids.Count > 0 ? $"{ids.Count} object(s)" : layers != null ? $"layers {layers}" : "all objects",
            note = "Written after the batch commits with the Map 3D exporter (.shp, .shx, .dbf). Objects of another geometry kind are skipped; " +
                   "check the file, or read it back with shapefile_import.",
        };
    }

    // ---------------------------------------------------------------- import

    private static object ShapefileImport(EditContext c, JsonElement p)
    {
        const string op = "shapefile_import";
        string path = NeedFullPath(p, "path", op);
        if (!SameName(Path.GetExtension(path), ".shp")) throw new ArgumentException($"{op}: path must end in .shp.");
        if (!File.Exists(path)) throw new ArgumentException($"{op}: file not found: {path}");
        string layer = StrParam(p, "layer") ?? Path.GetFileNameWithoutExtension(path);
        CheckSymbolName(layer, "layer");
        bool data = BoolParam(p, "object_data") ?? true;
        string table = StrParam(p, "table") ?? Path.GetFileNameWithoutExtension(path).Replace(' ', '_');
        MapApi.Require(op);

        c.AfterCommit.Add(() =>
        {
            var importer = MapApi.Service("Importer");
            MapApi.Call(importer, "Init", "SHP", path);
            int layersSeen = 0;
            foreach (var input in (IEnumerable)importer)
            {
                layersSeen++;
                MapApi.Call(input, "SetLayerName", "LayerNameDirect", layer);
                if (data) MapApi.Call(input, "SetDataMapping", "NewObjectDataOnly", table);
            }
            if (layersSeen == 0) throw new InvalidOperationException($"{op}: the Map importer found nothing to read in {Path.GetFileName(path)}.");
            MapApi.TrySet(importer, "ImportPolygonsAsClosedPolylines", true);
            var result = MapApi.Call(importer, "Import", true);
            Audit.Write(op, new { path, layer, table = data ? table : null, result = MapApi.Describe(result) });
        });
        return new
        {
            queued = true, path, layer, objectData = data ? table : null,
            note = "Imported after the batch commits with the Map 3D importer: features become points / polylines on 'layer', their " +
                   "attributes object data in the table named. Not part of the batch rollback (UNDO in Civil 3D undoes it); " +
                   "read the result with list_entities layer.",
        };
    }
}

/// <summary>Late-bound access to the Map 3D managed API (Autodesk.Gis.Map, ManagedMapApi.dll).</summary>
internal static class MapApi
{
    private static Assembly? _asm;

    private static Assembly? Load()
    {
        if (_asm != null) return _asm;
        _asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => SameName(a.GetName().Name, "ManagedMapApi"));
        if (_asm != null) return _asm;
        string root = Path.GetDirectoryName(typeof(Database).Assembly.Location) ?? "";
        foreach (var candidate in new[] { Path.Combine(root, "Map", "ManagedMapApi.dll"), Path.Combine(root, "ManagedMapApi.dll") })
            if (File.Exists(candidate))
            {
                try { return _asm = Assembly.LoadFrom(candidate); } catch { /* next */ }
            }
        return null;
    }

    public static void Require(string op)
    {
        if (Load() == null)
            throw new InvalidOperationException($"{op}: the AutoCAD Map 3D API (ManagedMapApi.dll) is not available in this Civil 3D; " +
                                                "it ships with Civil 3D, so check that the Map 3D components are installed (MAPEXPORT / MAPIMPORT).");
    }

    /// <summary>HostMapApplicationServices.Application.{Exporter | Importer}.</summary>
    public static object Service(string name)
    {
        var asm = Load() ?? throw new InvalidOperationException("The AutoCAD Map 3D API is not available.");
        var host = asm.GetType("Autodesk.Gis.Map.HostMapApplicationServices", true)!;
        var app = host.GetProperty("Application", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)
                  ?? throw new InvalidOperationException("The Map 3D application is not running in this Civil 3D session.");
        return app.GetType().GetProperty(name)!.GetValue(app)
               ?? throw new InvalidOperationException($"The Map 3D {name} is not available.");
    }

    /// <summary>Call a method by name; text arguments given for enum parameters are matched to the enum's names.</summary>
    public static object? Call(object target, string method, params object[] args)
    {
        var candidates = target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name == method && m.GetParameters().Length == args.Length).ToList();
        if (candidates.Count == 0) throw new InvalidOperationException($"Map 3D API: {target.GetType().Name}.{method} with {args.Length} argument(s) was not found in this release.");
        Exception? last = null;
        foreach (var m in candidates)
        {
            object?[] converted;
            try { converted = m.GetParameters().Select((par, i) => Convert(args[i], par.ParameterType)).ToArray(); }
            catch (ArgumentException ex) { last = ex; continue; }
            try { return m.Invoke(target, converted); }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw new InvalidOperationException($"Map 3D {target.GetType().Name}.{method}: {ex.InnerException.Message}", ex.InnerException);
            }
        }
        throw new InvalidOperationException($"Map 3D API: {target.GetType().Name}.{method}: {last?.Message}");
    }

    private static object? Convert(object value, Type type)
    {
        if (value == null || type.IsInstanceOfType(value)) return value;
        if (type.IsEnum && value is string s)
        {
            var names = Enum.GetNames(type);
            string? hit = names.FirstOrDefault(n => SameName(n, s)) ?? names.FirstOrDefault(n => n.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0);
            if (hit == null) throw new ArgumentException($"'{s}' is not one of {type.Name}: {string.Join(", ", names)}");
            return Enum.Parse(type, hit);
        }
        throw new ArgumentException($"a {value.GetType().Name} cannot be passed as {type.Name}");
    }

    public static void Set(object target, string property, object value)
    {
        var pi = target.GetType().GetProperty(property) ?? throw new InvalidOperationException($"Map 3D API: {target.GetType().Name}.{property} was not found in this release.");
        pi.SetValue(target, Convert(value, pi.PropertyType));
    }

    public static void TrySet(object target, string property, object value)
    {
        try { Set(target, property, value); } catch { /* optional setting of some releases */ }
    }

    /// <summary>The public numeric and text properties of a result object (entities exported, skipped ...).</summary>
    public static Dictionary<string, object?> Describe(object? result)
    {
        var d = new Dictionary<string, object?>();
        if (result == null) return d;
        foreach (var pi in result.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (pi.GetIndexParameters().Length > 0) continue;
            var t = pi.PropertyType;
            if (!(t.IsPrimitive || t == typeof(string) || t.IsEnum)) continue;
            try { var v = pi.GetValue(result); d[pi.Name] = t.IsEnum ? v?.ToString() : v; } catch { /* skip */ }
        }
        return d;
    }

    public static string DescribeText(object? result) => string.Join(", ", Describe(result).Select(kv => $"{kv.Key} {kv.Value}"));
}
