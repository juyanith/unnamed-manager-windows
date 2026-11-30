namespace UnnamedManager.Core.Windows;

/// The shape of a border (spec v25): a ring that sticks out `ring` pixels past a window's
/// edges and stops at them, with the window's corners at `radius` and its own outer
/// corners at `radius + ring`. Coverage is per pixel, from 0 to 255, with smooth edges.
public static class BorderRing
{
    /// Coverage for a `width` by `height` ring window, row by row from the top left.
    /// Only the band near the edges is worked out; the inside stays 0.
    public static byte[] Coverage(int width, int height, double ring, double radius)
    {
        var mask = new byte[Math.Max(0, width) * Math.Max(0, height)];
        if (width <= 0 || height <= 0 || ring <= 0) return mask;
        radius = Math.Max(0, radius);
        double outer = radius + ring;
        // Half sizes of the outer and inner rounded rectangles, about the center.
        double hw = width / 2.0, hh = height / 2.0, iw = hw - ring, ih = hh - ring;
        var band = (int)Math.Ceiling(outer + 1);
        for (var y = 0; y < height; y++)
        {
            var edgeRow = y < band || y >= height - band;
            for (var x = 0; x < width; x++)
            {
                if (!edgeRow && x == band && width - band > band) x = width - band;
                double px = x + 0.5 - hw, py = y + 0.5 - hh;
                var o = Clamp(0.5 - Distance(px, py, hw, hh, Math.Min(outer, Math.Min(hw, hh))));
                var i = iw > 0 && ih > 0 ? Clamp(0.5 - Distance(px, py, iw, ih, Math.Min(radius, Math.Min(iw, ih)))) : 0;
                mask[y * width + x] = (byte)Math.Round(255 * o * (1 - i));
            }
        }
        return mask;
    }

    /// The signed distance from a point to a rounded rectangle about the origin: below 0 inside.
    private static double Distance(double x, double y, double halfWidth, double halfHeight, double r)
    {
        double qx = Math.Abs(x) - (halfWidth - r), qy = Math.Abs(y) - (halfHeight - r);
        double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0);
        return Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0) - r;
    }

    private static double Clamp(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
}
