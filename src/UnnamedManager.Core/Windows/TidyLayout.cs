using UnnamedManager.Core.Config;

namespace UnnamedManager.Core.Windows;

/// Tidy Windows (spec v24, `window.tidy`): finds the straight cuts that split the windows
/// on a display into columns and rows, and snaps every edge to the display's steps. Pure
/// geometry, so the app and the tests can both ask it. Ported from the Mac's `TidyLayout`.
public static class TidyLayout
{
    public enum Axis { Vertical, Horizontal }

    /// One cut the layout found: the step its line is on, from the left or the top of the
    /// work area; how deep in the tree (0 for the first); the windows on each side, by
    /// index; the pixels of windows it crosses; and the windows that floated out of it.
    public sealed record Cut(Axis Axis, int Step, int Depth, IReadOnlyList<int> Before, IReadOnlyList<int> After, double Crossing,
        IReadOnlyList<int> Floating);

    /// A frame for each window by index, without the gap (a floating window keeps its
    /// own), the cuts in the order found, the groups no line split, and the floating windows.
    public sealed record Result(IReadOnlyList<PixelRect> Frames, IReadOnlyList<Cut> Cuts, IReadOnlyList<IReadOnlyList<int>> Shared,
        IReadOnlyList<int> Floating);

    private readonly record struct Box(double X0, double Y0, double X1, double Y1)
    {
        public double Width => X1 - X0;
        public double Height => Y1 - Y0;
        public bool Intersects(Box o) => X0 < o.X1 && o.X0 < X1 && Y0 < o.Y1 && o.Y0 < Y1;
    }

    /// An area in steps, and which of its sides windows reach: a cut, or, once the layout
    /// has a cut, the work area's edge. A side that isn't reached just snaps, so a lone
    /// window keeps its margin.
    private record struct Area(int X0, int X1, int Y0, int Y1, bool CutLeft = false, bool CutRight = false, bool CutTop = false, bool CutBottom = false);

    private sealed class Grid(PixelRect usable, StepCount steps, StepCount minCell, (int Across, int Down)[] needs)
    {
        public PixelRect Usable { get; } = usable;
        public StepCount MinCell { get; } = minCell;
        public (int Across, int Down)[] Needs { get; } = needs;
        public double StepWidth { get; } = (double)usable.Width / steps.Across;
        public double StepHeight { get; } = (double)usable.Height / steps.Down;
        private static int R(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
        public int X(int step) => Usable.X + R(step * StepWidth);
        public int Y(int step) => Usable.Y + R(step * StepHeight);
        public int NearestX(double value) => R((value - Usable.X) / StepWidth);
        public int NearestY(double value) => R((value - Usable.Y) / StepHeight);
    }

    private sealed class Plan(PixelRect[] frames)
    {
        public PixelRect[] Frames { get; } = frames;
        public List<Cut> Cuts { get; } = [];
        public List<IReadOnlyList<int>> Shared { get; } = [];
        public List<int> Floating { get; } = [];
    }

    /// `windows` are front to back, as Windows lists them. The order decides which windows
    /// float out of a cut: a window in front of windows on both sides of a line doesn't
    /// stop it. `minimums` are the smallest sizes in pixels, by window, from each app's
    /// `minWidth` and `minHeight`; `minCell` is what the window on the other side of a cut
    /// keeps when the cut moves for one.
    public static Result Tidy(PixelRect usable, StepCount steps, IReadOnlyList<PixelRect> windows,
        IReadOnlyList<(int Width, int Height)>? minimums = null, StepCount? minCell = null)
    {
        steps = steps.Clamped;
        var cell = (minCell ?? WindowSettings.StandardMinCell).Clamped;
        double stepWidth = (double)usable.Width / steps.Across, stepHeight = (double)usable.Height / steps.Down;
        static int Need(double size, double step, int total) => size > 0 && step > 0 ? Math.Min(total, (int)Math.Ceiling(size / step - 0.000001)) : 0;
        var needs = Enumerable.Range(0, windows.Count).Select(i => minimums is not null && i < minimums.Count
            ? (Need(minimums[i].Width, stepWidth, steps.Across), Need(minimums[i].Height, stepHeight, steps.Down)) : (0, 0)).ToArray();
        var grid = new Grid(usable, steps, new StepCount(Math.Min(cell.Across, steps.Across), Math.Min(cell.Down, steps.Down)), needs);
        // Only the part of each window on the work area counts.
        var clipped = windows.Select(f =>
        {
            double x0 = Math.Max(f.X, usable.X), y0 = Math.Max(f.Y, usable.Y), x1 = Math.Min(f.Right, usable.Right), y1 = Math.Min(f.Bottom, usable.Bottom);
            return x1 > x0 && y1 > y0 ? new Box(x0, y0, x1, y1) : new Box(usable.CenterX, usable.CenterY, usable.CenterX, usable.CenterY);
        }).ToArray();
        var whole = new Area(0, steps.Across, 0, steps.Down);
        // A window its area would make less than half or more than twice its width or
        // height floats instead, and the layout is found again without it: a small window
        // wedged between two others doesn't get a strip, and one left in empty space isn't
        // blown up to fill it.
        var squeezed = new List<int>();
        while (true)
        {
            var plan = new Plan([.. windows]);
            var taking = Enumerable.Range(0, windows.Count).Where(i => !squeezed.Contains(i)).ToList();
            if (taking.Count > 0) Split(taking, whole, 0, clipped, grid, plan);
            var more = taking.Where(i => !plan.Floating.Contains(i) && clipped[i].Width > 0
                && (plan.Frames[i].Width < clipped[i].Width / 2 || plan.Frames[i].Height < clipped[i].Height / 2
                    || plan.Frames[i].Width > clipped[i].Width * 2 || plan.Frames[i].Height > clipped[i].Height * 2)).ToList();
            if (more.Count == 0 || more.Count == taking.Count)
            {
                // Floating windows stay exactly where they are: the plan starts with their frames.
                for (var i = 0; i < windows.Count; i++)
                    if (squeezed.Contains(i)) plan.Frames[i] = windows[i];
                plan.Floating.AddRange(squeezed);
                return new Result(plan.Frames, plan.Cuts, plan.Shared, plan.Floating);
            }
            squeezed.AddRange(more);
        }
    }

    /// How far a line may cross a window: a quarter of it, at least half a step and at most one step.
    public static double Allowance(double length, double step) => Math.Min(step, Math.Max(length / 4, step / 2));

    private sealed record Candidate(Axis Axis, List<int> Before, List<int> After, int Step, double Crossing, double Cost, List<int> Floating);

    private static void Split(List<int> group, Area area, int depth, Box[] frames, Grid grid, Plan plan)
    {
        if (group.Count > 1 && BestCut(group, area, frames, grid) is { } best)
        {
            var step = Room(best, area, grid);
            // A layout with a cut fills the display: margins at its edges close.
            if (depth == 0) area = area with { CutLeft = true, CutRight = true, CutTop = true, CutBottom = true };
            plan.Cuts.Add(new Cut(best.Axis, step, depth, best.Before, best.After, best.Crossing, best.Floating));
            // A floating window stays exactly where it is, in front.
            plan.Floating.AddRange(best.Floating);
            Area first, second;
            if (best.Axis == Axis.Vertical)
            {
                first = area with { X1 = step, CutRight = true };
                second = area with { X0 = step, CutLeft = true };
            }
            else
            {
                first = area with { Y1 = step, CutBottom = true };
                second = area with { Y0 = step, CutTop = true };
            }
            Split(best.Before, first, depth + 1, frames, grid, plan);
            Split(best.After, second, depth + 1, frames, grid, plan);
            return;
        }
        if (group.Count > 1) plan.Shared.Add(group);
        Snap(group, area, frames, grid, plan);
    }

    /// A cut that would make a window smaller than its app's smallest size moves away
    /// from it, as long as the windows on the other side keep at least `minCell`.
    /// Otherwise it stays where it fell.
    private static int Room(Candidate cut, Area area, Grid grid)
    {
        var vertical = cut.Axis == Axis.Vertical;
        int lo = vertical ? area.X0 : area.Y0, hi = vertical ? area.X1 : area.Y1;
        var floor = Math.Max(1, vertical ? grid.MinCell.Across : grid.MinCell.Down);
        int Need(List<int> side) => side.Select(i => vertical ? grid.Needs[i].Across : grid.Needs[i].Down).DefaultIfEmpty(0).Max();
        var at = cut.Step;
        if (at - lo < Need(cut.Before) && hi - (lo + Need(cut.Before)) >= floor) at = lo + Need(cut.Before);
        if (hi - at < Need(cut.After) && hi - Need(cut.After) - lo >= floor) at = hi - Need(cut.After);
        return Math.Min(hi - 1, Math.Max(lo + 1, at));
    }

    /// The line that crosses the least, of those that work on either axis: fewer windows
    /// set aside first. A tie goes to the vertical line on a wide display, the horizontal
    /// one on a tall display.
    private static Candidate? BestCut(List<int> group, Area area, Box[] frames, Grid grid)
    {
        var vertical = Candidates(group, Axis.Vertical, area, frames, grid);
        var horizontal = Candidates(group, Axis.Horizontal, area, frames, grid);
        var all = grid.Usable.Width >= grid.Usable.Height ? [.. vertical, .. horizontal] : horizontal.Concat(vertical).ToList();
        Candidate? best = null;
        foreach (var c in all)
            if (best is null || c.Floating.Count < best.Floating.Count || (c.Floating.Count == best.Floating.Count && c.Cost < best.Cost - 0.001))
                best = c;
        return best;
    }

    private static List<Candidate> Candidates(List<int> group, Axis axis, Area area, Box[] frames, Grid grid)
    {
        var vertical = axis == Axis.Vertical;
        var step = vertical ? grid.StepWidth : grid.StepHeight;
        double Low(int i) => vertical ? frames[i].X0 : frames[i].Y0;
        double High(int i) => vertical ? frames[i].X1 : frames[i].Y1;
        // Lines worth trying: every window's edges, and halfway between one window's far
        // edge and another's near edge, so two windows that overlap a little can each be
        // crossed by half of it.
        var lines = group.SelectMany(i => new[] { Low(i), High(i) })
            .Concat(group.SelectMany(i => group.Select(j => (High(i) + Low(j)) / 2)))
            .Distinct().Order().ToList();
        // For each way of splitting the group, the line that crosses least.
        var found = new Dictionary<string, Candidate>();
        foreach (var line in lines)
        {
            List<int> before = [], after = [], blocking = [];
            double crossing = 0;
            foreach (var i in group)
            {
                double ahead = Math.Max(0, High(i) - Math.Max(Low(i), line)), behind = Math.Max(0, Math.Min(High(i), line) - Low(i));
                var room = Allowance(High(i) - Low(i), step);
                if (ahead <= room && (ahead <= behind || behind > room)) { before.Add(i); crossing += ahead; }
                else if (behind <= room) { after.Add(i); crossing += behind; }
                else blocking.Add(i);
            }
            // A window the line crosses too far floats out of the cut when it's in front of
            // a window on each side; otherwise the line fails. Lower indices are in front.
            bool InFront(List<int> side, int i) => side.Any(j => j > i && frames[j].Intersects(frames[i]));
            if (!blocking.All(i => InFront(before, i) && InFront(after, i)) || before.Count == 0 || after.Count == 0) continue;
            var key = string.Join(",", before.Order());
            if (found.TryGetValue(key, out var known) && known.Crossing <= crossing) continue;
            // Halfway between the groups' facing edges, on the nearest step inside the area.
            var edge = (before.Max(High) + after.Min(Low)) / 2;
            int lo = vertical ? area.X0 : area.Y0, hi = vertical ? area.X1 : area.Y1;
            if (hi - lo < 2) continue;
            var at = Math.Min(hi - 1, Math.Max(lo + 1, vertical ? grid.NearestX(edge) : grid.NearestY(edge)));
            found[key] = new Candidate(axis, before, after, at, crossing, crossing / step, blocking);
        }
        // In order of the split, so the choice between equal ones is the same every time.
        return [.. found.OrderBy(p => p.Value.Before, Lexicographic.Instance).Select(p => p.Value)];
    }

    private sealed class Lexicographic : IComparer<List<int>>
    {
        public static readonly Lexicographic Instance = new();

        public int Compare(List<int>? a, List<int>? b)
        {
            var x = a!.Order().ToList();
            var y = b!.Order().ToList();
            for (var i = 0; i < Math.Min(x.Count, y.Count); i++)
                if (x[i] != y[i]) return x[i].CompareTo(y[i]);
            return x.Count.CompareTo(y.Count);
        }
    }

    /// A group no line splits: each window snaps its own edges to the nearest step. A side
    /// that faces a cut goes to the cut when the window reaches furthest that way in its
    /// group, so neighbors meet.
    private static void Snap(List<int> group, Area area, Box[] frames, Grid grid, Plan plan)
    {
        double furthestLeft = group.Min(i => frames[i].X0), furthestRight = group.Max(i => frames[i].X1);
        double furthestUp = group.Min(i => frames[i].Y0), furthestDown = group.Max(i => frames[i].Y1);
        double tieX = grid.StepWidth / 2, tieY = grid.StepHeight / 2;
        foreach (var i in group)
        {
            var f = frames[i];
            var left = area.CutLeft && f.X0 - furthestLeft <= tieX ? area.X0 : grid.NearestX(f.X0);
            var right = area.CutRight && furthestRight - f.X1 <= tieX ? area.X1 : grid.NearestX(f.X1);
            var top = area.CutTop && f.Y0 - furthestUp <= tieY ? area.Y0 : grid.NearestY(f.Y0);
            var bottom = area.CutBottom && furthestDown - f.Y1 <= tieY ? area.Y1 : grid.NearestY(f.Y1);
            left = Math.Min(Math.Max(left, area.X0), area.X1 - 1);
            right = Math.Max(Math.Min(right, area.X1), left + 1);
            top = Math.Min(Math.Max(top, area.Y0), area.Y1 - 1);
            bottom = Math.Max(Math.Min(bottom, area.Y1), top + 1);
            plan.Frames[i] = PixelRect.FromEdges(grid.X(left), grid.Y(top), grid.X(right), grid.Y(bottom));
        }
    }
}
