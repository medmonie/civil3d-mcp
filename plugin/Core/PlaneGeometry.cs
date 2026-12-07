namespace C3dMcpBridge;

/// <summary>Plane geometry for drawing data at large (map grid) coordinates.</summary>
internal static class PlaneGeometry
{
    /// <summary>
    /// Area and centroid of a polyline that is closed, or whose last vertex is within closeTolerance (drawing units) of
    /// its first, e.g. a basin or plot outline drawn without "Close". The shoelace sums are taken about the first vertex:
    /// on raw coordinates (about 677 000, 815 000) floating-point cancellation moved centroids by up to 1.7 m. Arc
    /// segments count as chords (see hasArcs). Null for an open polyline.
    /// </summary>
    public static object? AreaCentroid(Polyline pl, double closeTolerance = 0.05)
    {
        int n = pl.NumberOfVertices;
        if (n < 3) return null;
        var pts = Enumerable.Range(0, n).Select(i => pl.GetPoint2dAt(i)).ToList();
        double gap = pts[0].GetDistanceTo(pts[n - 1]);
        if (!pl.Closed && gap > closeTolerance) return null;
        if (gap < 0.01 && n > 3) pts.RemoveAt(pts.Count - 1);   // the last vertex repeats the first
        double ox = pts[0].X, oy = pts[0].Y, a = 0, cx = 0, cy = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            double px = pts[i].X - ox, py = pts[i].Y - oy;
            double qx = pts[(i + 1) % pts.Count].X - ox, qy = pts[(i + 1) % pts.Count].Y - oy;
            double cr = px * qy - qx * py;
            a += cr; cx += (px + qx) * cr; cy += (py + qy) * cr;
        }
        a /= 2;
        if (Math.Abs(a) < 1e-12) return null;
        return new
        {
            area = Math.Round(Math.Abs(a), 4),
            centroid = new[] { Math.Round(cx / (6 * a) + ox, 4), Math.Round(cy / (6 * a) + oy, 4) },
            lastToFirst = Math.Round(gap, 4), hasArcs = pl.HasBulges,
        };
    }
}
