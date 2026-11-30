using UnnamedManager.Core.Config;

namespace UnnamedManager.Core.Windows;

/// The edge strip (spec v25): how Tidy Windows and Arrange Windows make room for windows
/// pinned in place. A pinned window that covers a whole side of the area left, to within
/// one step, takes a strip from its far edge to that side, rounded out to a step; the
/// layout uses the rest, which is still a rectangle. Windows are taken one at a time, in
/// the order they were pinned. Any other pinned window floats.
public static class EdgeStrip
{
    /// What's left of the usable area, and which pinned windows, by index, took a strip or float.
    public sealed record Result(PixelRect Area, IReadOnlyList<int> Strips, IReadOnlyList<int> Floating);

    /// `pinned` are the frames of the windows pinned in place on the display, in the order they were pinned.
    public static Result Area(PixelRect usable, StepCount steps, IReadOnlyList<PixelRect> pinned)
    {
        steps = steps.Clamped;
        double stepWidth = (double)usable.Width / steps.Across, stepHeight = (double)usable.Height / steps.Down;
        // Step lines, as Steps places them, measured from the usable area.
        int LineX(int i) => usable.X + (int)Math.Round(i * stepWidth, MidpointRounding.AwayFromZero);
        int LineY(int i) => usable.Y + (int)Math.Round(i * stepHeight, MidpointRounding.AwayFromZero);
        static int Up(int v, double step, int origin) => (int)Math.Ceiling((v - origin) / step - 0.001);
        static int Down(int v, double step, int origin) => (int)Math.Floor((v - origin) / step + 0.001);

        var area = usable;
        List<int> strips = [], floating = [];
        for (var index = 0; index < pinned.Count; index++)
        {
            var frame = pinned[index];
            var tall = frame.Y <= area.Y + stepHeight && frame.Bottom >= area.Bottom - stepHeight;
            var wide = frame.X <= area.X + stepWidth && frame.Right >= area.Right - stepWidth;
            // Each side the window covers, with the area it would leave.
            List<PixelRect> options = [];
            if (tall && Math.Abs(frame.X - area.X) <= stepWidth)
            {
                var edge = LineX(Up(frame.Right, stepWidth, usable.X));
                options.Add(PixelRect.FromEdges(edge, area.Y, area.Right, area.Bottom));
            }
            if (tall && Math.Abs(frame.Right - area.Right) <= stepWidth)
            {
                var edge = LineX(Down(frame.X, stepWidth, usable.X));
                options.Add(PixelRect.FromEdges(area.X, area.Y, edge, area.Bottom));
            }
            if (wide && Math.Abs(frame.Y - area.Y) <= stepHeight)
            {
                var edge = LineY(Up(frame.Bottom, stepHeight, usable.Y));
                options.Add(PixelRect.FromEdges(area.X, edge, area.Right, area.Bottom));
            }
            if (wide && Math.Abs(frame.Bottom - area.Bottom) <= stepHeight)
            {
                var edge = LineY(Down(frame.Y, stepHeight, usable.Y));
                options.Add(PixelRect.FromEdges(area.X, area.Y, area.Right, edge));
            }
            // The strip must leave at least one step each way; of the sides that do, the
            // narrowest strip wins, so the most room is left.
            var left = options.Where(o => o.Width >= stepWidth - 0.5 && o.Height >= stepHeight - 0.5).ToList();
            if (left.Count > 0)
            {
                area = left.MaxBy(o => (long)o.Width * o.Height);
                strips.Add(index);
            }
            else
            {
                floating.Add(index);
            }
        }
        return new Result(area, strips, floating);
    }

    /// The steps that cover what a strip leaves: the strips end on step lines, so it's a
    /// whole number of them.
    public static StepCount StepsLeft(PixelRect usable, StepCount steps, PixelRect area)
    {
        steps = steps.Clamped;
        return new StepCount(
            Math.Max(1, (int)Math.Round(area.Width / ((double)usable.Width / steps.Across), MidpointRounding.AwayFromZero)),
            Math.Max(1, (int)Math.Round(area.Height / ((double)usable.Height / steps.Down), MidpointRounding.AwayFromZero)));
    }
}
