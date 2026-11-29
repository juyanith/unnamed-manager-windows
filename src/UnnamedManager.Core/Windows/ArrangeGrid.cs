using UnnamedManager.Core.Config;

namespace UnnamedManager.Core.Windows;

/// The grid Arrange Windows makes, and which window goes in which cell (spec v8, with the
/// focused window's cell from spec v9, on steps from spec v24). Pure, so the app and the
/// tests can both ask it. Ported from the Mac's `ArrangeGrid`.
public static class ArrangeGrid
{
    /// One cell, as fractions of the work area. Neighbours get the same value for the edge
    /// they share, so they round to the same pixel.
    public readonly record struct Cell(double MinX, double MaxX, double MinY, double MaxY)
    {
        /// The cell in the work area, before the gap. Edges round to whole pixels.
        public PixelRect Rect(PixelRect work)
        {
            static int R(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
            return PixelRect.FromEdges(work.X + R(MinX * work.Width), work.Y + R(MinY * work.Height),
                work.X + R(MaxX * work.Width), work.Y + R(MaxY * work.Height));
        }
    }

    /// How many windows each group holds, for `count` windows in `groups` columns or rows.
    /// The plain grid has `Per` cells in every group, and the spare ones have no window.
    /// The focused window, in the group `focused`, gets the spare cells: its cell spans
    /// `Span` cells there. With more spare cells than its group has, the other groups
    /// share the rest, the ones with a single window on the right or at the top.
    public static (IReadOnlyList<int> Sizes, int Per, int? Focused, int Span) Shape(int count, int groups, bool rows, int focused)
    {
        int per = (count + groups - 1) / groups, spare = groups * per - count;
        if (spare <= 0) return (Enumerable.Repeat(per, groups).ToList(), per, null, 1);
        int span = Math.Min(spare + 1, per), own = per - span + 1;
        int others = groups - 1, each = (count - own) / others, extra = (count - own) % others;
        var sizes = Enumerable.Range(0, others).Select(i => each + ((rows ? i >= others - extra : i < extra) ? 1 : 0)).ToList();
        sizes.Insert(focused, own);
        return (sizes, per, focused, span);
    }

    /// Where each window goes. `windows` are the frames of the candidates on the display,
    /// the focused one first, then front to back. The result has an index into `windows`
    /// and its cell, for the windows that are arranged; the others stay as they are.
    /// `tolerance` is how close two centers must be to count as the same (2 points).
    ///
    /// Cells land on the display's `steps` (spec v24): the groups share the steps along
    /// them, and each group's cells share its steps the other way, the leftover steps
    /// going one each from the left or the top. `minCell` sets the most columns and rows
    /// the app picks. `minimums` are the smallest sizes in pixels, by window, from each
    /// app's `minWidth` and `minHeight`.
    public static IReadOnlyList<(int Window, Cell Cell)> Plan(ArrangeAction action, StepCount steps, StepCount minCell, PixelRect usable,
        IReadOnlyList<PixelRect> windows, int tolerance, IReadOnlyList<(int Width, int Height)>? minimums = null)
    {
        if (windows.Count == 0) return [];
        steps = steps.Clamped;
        minCell = minCell.Clamped;
        var cell = new StepCount(Math.Min(minCell.Across, steps.Across), Math.Min(minCell.Down, steps.Down));
        int maxColumns = Math.Max(1, steps.Across / cell.Across), maxRows = Math.Max(1, steps.Down / cell.Down);
        var count = action.Count ?? Math.Max(1, Math.Min(windows.Count, maxColumns * maxRows));
        var rows = action.Layout == "rows" || (action.Layout == "auto" && usable.Height > usable.Width);
        var used = Enumerable.Range(0, Math.Min(count, windows.Count)).Select(i => (int?)i).ToList();
        // Along the groups, and across one.
        int alongSteps = rows ? steps.Down : steps.Across, acrossSteps = rows ? steps.Across : steps.Down;
        var floor = rows ? cell.Down : cell.Across;

        // The steps a window needs, along the groups or across one.
        int Need(int window, bool along)
        {
            if (minimums is null || window >= minimums.Count) return 0;
            var byWidth = along != rows;
            double size = byWidth ? minimums[window].Width : minimums[window].Height;
            var total = along ? alongSteps : acrossSteps;
            var step = (double)(byWidth ? usable.Width : usable.Height) / total;
            if (size <= 0 || step <= 0) return 0;
            return Math.Min(total, (int)Math.Ceiling(size / step - 0.000001));
        }

        // Windows keep the order they're in: by center along the groups, or across one.
        // Centers within the tolerance are the same; what's still tied goes by use, the
        // window used more recently further right, or further up.
        bool Before(int a, int b, bool along)
        {
            var byX = along != rows;
            foreach (var key in byX ? new Func<PixelRect, double>[] { r => r.CenterX, r => r.CenterY } : [r => r.CenterY, r => r.CenterX])
                if (Math.Abs(key(windows[a]) - key(windows[b])) > tolerance) return key(windows[a]) < key(windows[b]);
            return byX ? a > b : a < b;
        }

        // A missing window (null) counts as furthest left and furthest down, so the empty cells end there.
        List<int?> Ordered(IEnumerable<int?> members, bool along)
        {
            var list = members.ToList();
            var real = new List<int>();
            foreach (var m in list.OfType<int>())
            {
                var at = real.FindIndex(r => Before(m, r, along));
                real.Insert(at < 0 ? real.Count : at, m);
            }
            var missing = Enumerable.Repeat<int?>(null, list.Count - real.Count);
            var present = real.Select(r => (int?)r);
            return along != rows ? [.. missing, .. present] : [.. present, .. missing];
        }

        // The grid in `groups` groups, or null when a window's smallest size leaves the
        // other groups less than `minCell`.
        List<(int Window, Cell Cell)>? Layout(int groups)
        {
            // The focused window stays in the group its center is in, by the groups' steps.
            var center = rows ? (windows[0].CenterY - usable.Y) / usable.Height : (windows[0].CenterX - usable.X) / usable.Width;
            var plain = Bounds(alongSteps, [.. Enumerable.Repeat(1, groups)], [], 1) ?? [0, 1];
            var home = 0;
            if (double.IsFinite(center))
            {
                var next = plain.Skip(1).ToList().FindIndex(edge => center < edge);
                home = Math.Max(0, (next < 0 ? groups : next + 1) - 1);
            }
            var shape = Shape(count, groups, rows, home);
            var order = Ordered(used.Concat(Enumerable.Repeat<int?>(null, count - used.Count)), along: true);
            // The focused window is dealt into its own group; the others fill the groups in order.
            if (shape.Focused is not null) order.RemoveAll(m => m == 0);
            var taken = 0;
            // Each group's members across it, with how many of its cells each spans.
            var members = new List<List<(int? Window, int Span)>>();
            for (var group = 0; group < shape.Sizes.Count; group++)
            {
                var own = group == shape.Focused;
                var these = order.Skip(taken).Take(own ? shape.Sizes[group] - 1 : shape.Sizes[group]).ToList();
                taken += these.Count;
                // The focused window's group keeps the plain grid's cells; another group splits equally.
                members.Add([.. Ordered(own ? [.. these, 0] : these, along: false).Select(m => (m, own && m == 0 ? shape.Span : 1))]);
            }
            var groupNeeds = members.Select(list => list.Where(m => m.Window is not null).Select(m => Need(m.Window!.Value, along: true)).DefaultIfEmpty(0).Max()).ToList();
            if (Bounds(alongSteps, [.. Enumerable.Repeat(1, groups)], groupNeeds, floor) is not { } along) return null;
            var result = new List<(int, Cell)>();
            for (var group = 0; group < members.Count; group++)
            {
                var list = members[group];
                var needs = list.Select(m => m.Window is { } w ? Need(w, along: false) : 0).ToList();
                var spans = list.Select(m => m.Span).ToList();
                var across = Bounds(acrossSteps, spans, needs, 1) ?? Bounds(acrossSteps, spans, [], 1)!;
                for (var i = 0; i < list.Count; i++)
                {
                    if (list[i].Window is not { } window) continue;
                    double a0 = along[group], a1 = along[group + 1], b0 = across[i], b1 = across[i + 1];
                    result.Add((window, rows ? new Cell(b0, b1, a0, a1) : new Cell(a0, a1, b0, b1)));
                }
            }
            return result;
        }

        var groups = Math.Min(count, Math.Max(1, action.Groups ?? (rows ? maxRows : maxColumns)));
        while (groups > 1 && Layout(groups) is null) groups--;
        return Layout(groups) ?? [];
    }

    /// Where members' cells start and end, as fractions, for members that span `spans`
    /// cells each over `total` steps. Each cell gets the steps divided by the cells,
    /// rounded down, and the leftover steps go one each from the start. A member that
    /// `needs` more steps gets them, from the others, which keep at least `floor` steps a
    /// cell; null when they can't. With fewer steps than cells, the cells split equally.
    public static IReadOnlyList<double>? Bounds(int total, IReadOnlyList<int> spans, IReadOnlyList<int> needs, int floor)
    {
        var cells = spans.Sum();
        if (cells <= 0) return [0];
        List<double> Edges(IEnumerable<int> sizes)
        {
            var edges = new List<double> { 0 };
            var at = 0;
            foreach (var s in sizes) edges.Add((double)(at += s) / total);
            return edges;
        }
        if (total < cells)
        {
            var edges = new List<double> { 0 };
            var start = 0;
            foreach (var span in spans) edges.Add((double)(start += span) / cells);
            return edges;
        }
        // `steps` over the cells of `of`, each member the sum of its cells.
        static List<int> Share(int steps, IReadOnlyList<int> of)
        {
            var count = Math.Max(1, of.Sum());
            int each = steps / count, extra = steps % count, cell = 0;
            var result = new List<int>();
            foreach (var span in of)
            {
                var sum = 0;
                for (var c = cell; c < cell + span; c++) sum += each + (c < extra ? 1 : 0);
                cell += span;
                result.Add(sum);
            }
            return result;
        }
        var sizes = Share(total, spans);
        var fix = new HashSet<int>();
        while (true)
        {
            var shortOnes = Enumerable.Range(0, sizes.Count).Where(i => !fix.Contains(i) && i < needs.Count && sizes[i] < needs[i]).ToList();
            if (shortOnes.Count == 0) return Edges(sizes);
            fix.UnionWith(shortOnes);
            var others = Enumerable.Range(0, sizes.Count).Where(i => !fix.Contains(i)).ToList();
            var room = total - fix.Sum(i => Math.Min(needs[i], total));
            if (others.Count == 0)
            {
                if (room < 0) return null;
                // Every member is fixed: the steps left over go one each from the start.
                var extra = Share(room, [.. Enumerable.Repeat(1, sizes.Count)]);
                return Edges(Enumerable.Range(0, sizes.Count).Select(i => Math.Min(needs[i], total) + extra[i]));
            }
            var otherSpans = others.Select(i => spans[i]).ToList();
            if (room < otherSpans.Sum() * floor) return null;
            var shared = Share(room, otherSpans);
            foreach (var i in fix) sizes[i] = Math.Min(needs[i], total);
            for (var k = 0; k < others.Count; k++) sizes[others[k]] = shared[k];
        }
    }
}
