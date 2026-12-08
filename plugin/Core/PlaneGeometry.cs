namespace C3dMcpBridge;

/// <summary>Plane geometry for drawing data at large (map grid) coordinates.</summary>
internal static class PlaneGeometry
{
    /// <summary>
    /// Area and centroid of a polyline that is closed, or whose last vertex is within closeTolerance (drawing units) of
    /// its first, e.g. a basin or plot outline drawn without "Close". The shoelace sums are taken about the first vertex:
    /// on raw coordinates (about 677 000, 815 000) floating-point cancellation moved centroids by metres. Arc segments
    /// are exact: each adds or removes its circular segment (area and centroid). Null for an open polyline.
    /// </summary>
    public static object? AreaCentroid(Polyline pl, double closeTolerance = 0.05)
    {
        int n = pl.NumberOfVertices;
        if (n < 3) return null;
        var pts = Enumerable.Range(0, n).Select(i => pl.GetPoint2dAt(i)).ToList();
        var bulges = Enumerable.Range(0, n).Select(i => pl.GetBulgeAt(i)).ToList();
        double gap = pts[0].GetDistanceTo(pts[n - 1]);
        if (!pl.Closed && gap > closeTolerance) return null;
        if (gap < 0.01 && n > 3) { pts.RemoveAt(n - 1); bulges.RemoveAt(n - 1); }   // the last vertex repeats the first
        else if (!pl.Closed) bulges[n - 1] = 0;   // the short closing gap of an open outline is a straight line
        int m = pts.Count;
        double ox = pts[0].X, oy = pts[0].Y, a = 0, sx = 0, sy = 0;
        for (int i = 0; i < m; i++)
        {
            double px = pts[i].X - ox, py = pts[i].Y - oy;
            double qx = pts[(i + 1) % m].X - ox, qy = pts[(i + 1) % m].Y - oy;
            double cr = px * qy - qx * py;
            a += cr / 2; sx += (px + qx) * cr / 6; sy += (py + qy) * cr / 6;

            double b = bulges[i];
            double dx = qx - px, dy = qy - py, c = Math.Sqrt(dx * dx + dy * dy);
            if (b == 0 || c < 1e-12) continue;
            // Circular segment between the chord and the arc: positive bulge (counter-clockwise arc) lies right of the chord.
            double theta = 4 * Math.Atan(Math.Abs(b)), half = theta / 2;
            double r = c / (2 * Math.Sin(half)), sagitta = Math.Abs(b) * c / 2;
            double nx = b > 0 ? dy / c : -dy / c, ny = b > 0 ? -dx / c : dx / c;   // unit normal toward the arc
            double cx0 = (px + qx) / 2 + nx * (sagitta - r), cy0 = (py + qy) / 2 + ny * (sagitta - r);   // arc centre
            double segArea = r * r / 2 * (theta - Math.Sin(theta));
            double d = 4 * r * Math.Pow(Math.Sin(half), 3) / (3 * (theta - Math.Sin(theta)));   // centre to segment centroid
            double signed = b > 0 ? segArea : -segArea;
            a += signed; sx += signed * (cx0 + nx * d); sy += signed * (cy0 + ny * d);
        }
        if (Math.Abs(a) < 1e-12) return null;
        return new
        {
            area = Math.Round(Math.Abs(a), 4),
            centroid = new[] { Math.Round(sx / a + ox, 4), Math.Round(sy / a + oy, 4) },
            lastToFirst = Math.Round(gap, 4), hasArcs = pl.HasBulges,
        };
    }
}
