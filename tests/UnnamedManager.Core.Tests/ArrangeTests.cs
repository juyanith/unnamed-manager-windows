using UnnamedManager.Core.Config;
using UnnamedManager.Core.Windows;
using Xunit;

namespace UnnamedManager.Core.Tests;

/// Arrange Windows (spec v8, v9): the grid, the order, the focused window's cell. Ported
/// from the Mac's ArrangeTests, so both apps lay out the same windows the same way.
public class ArrangeTests
{
    private static readonly PixelRect Wide = new(0, 25, 1440, 875), Tall = new(0, 0, 1080, 1920), Small = new(100, 100, 800, 600);
    private static readonly PixelRect Left = new(0, 25, 720, 875), Right = new(720, 25, 720, 875);
    private static readonly PixelRect TopLeft = new(0, 25, 720, 438), BottomLeft = new(0, 463, 720, 437);
    private static readonly PixelRect TopRight = new(720, 25, 720, 438), BottomRight = new(720, 463, 720, 437);

    /// The frame each window gets, without the gap, by its index; null for a window left alone.
    /// `minCell` is 6 by 6 steps by default, which on these 12 by 12 step displays allows 2 by 2.
    private static PixelRect?[] Arranged(ArrangeAction action, PixelRect[] windows, StepCount? minCell = null, StepCount? steps = null,
        PixelRect? usable = null, (int, int)[]? minimums = null)
    {
        var area = usable ?? Wide;
        var plan = ArrangeGrid.Plan(action, steps ?? DisplaySteps.Guess(area.Width, area.Height), minCell ?? WindowSettings.StandardMinCell,
            area, windows, 2, minimums);
        return [.. Enumerable.Range(0, windows.Length).Select(i => plan.Where(p => p.Window == i).Select(p => (PixelRect?)p.Cell.Rect(area)).FirstOrDefault())];
    }

    private static PixelRect?[] Arranged(params PixelRect[] windows) => Arranged(new ArrangeAction(), windows);

    [Fact]
    public void TwoWindowsKeepTheirOrderWhicheverHasFocus()
    {
        PixelRect a = new(50, 100, 600, 500), b = new(500, 200, 600, 500);
        Assert.Equal([Left, Right], Arranged(a, b));
        Assert.Equal([Right, Left], Arranged(b, a));
    }

    [Fact]
    public void WindowsInTheSameSpotGoByUseTheFocusedOneOnTheRightOrAtTheTop()
    {
        Assert.Equal([Right, Left], Arranged(Small, Small));
        Assert.Equal([new PixelRect(0, 25, 1440, 438), new PixelRect(0, 463, 1440, 437)], Arranged(new ArrangeAction(Layout: "rows"), [Small, Small]));
    }

    [Fact]
    public void ArrangedWindowsStayWhenItRunsAgain()
    {
        Assert.Equal([Right, Left], Arranged(Right, Left));
        Assert.Equal([Left, Right], Arranged(Left, Right));
        Assert.Equal([Right, BottomLeft, TopLeft], Arranged(new ArrangeAction(3), [Right, BottomLeft, TopLeft]));
    }

    [Fact]
    public void ThreeWindowsInTwoColumnsTheFocusedOneTakesTheColumnOnItsSide()
    {
        PixelRect focused = new(0, 30, 400, 300), upper = new(600, 40, 400, 300), lower = new(300, 500, 400, 300);
        Assert.Equal([Left, BottomRight, TopRight], Arranged(new ArrangeAction(3), [focused, lower, upper]));
        Assert.Equal([Right, TopLeft, BottomLeft], Arranged(new ArrangeAction(3), [TopRight, Left, BottomRight]));
    }

    private static PixelRect?[] Five(int place)
    {
        var windows = Enumerable.Range(0, 5).Select(i => new PixelRect(100 + 200 * i, 100 + 50 * i, 400, 300)).ToList();
        var focused = windows[place];
        windows.RemoveAt(place);
        windows.Insert(0, focused);
        var frames = Arranged(new ArrangeAction(5), [.. windows], minCell: new(4, 6)).ToList();
        var first = frames[0];
        frames.RemoveAt(0);
        frames.Insert(place, first);
        return [.. frames];
    }

    private static PixelRect Cell(int column, int? row) => row switch
    {
        0 => new(480 * column, 25, 480, 438),
        1 => new(480 * column, 463, 480, 437),
        _ => new(480 * column, 25, 480, 875),
    };

    [Fact]
    public void FiveWindowsInThreeColumnsTheFocusedOneFillsItsColumn()
    {
        Assert.Equal([Cell(0, 0), Cell(0, 1), Cell(1, 0), Cell(1, 1), Cell(2, null)], Five(4));
        Assert.Equal([Cell(0, 0), Cell(0, 1), Cell(1, null), Cell(2, 0), Cell(2, 1)], Five(2));
        Assert.Equal([Cell(0, null), Cell(1, 0), Cell(1, 1), Cell(2, 0), Cell(2, 1)], Five(0));
    }

    [Fact]
    public void EightWindowsInThreeColumnsTheFocusedOneTakesTheSpareCell()
    {
        PixelRect[] windows = [new(900, 500, 400, 300), new(900, 40, 400, 300), .. Enumerable.Range(0, 6).Select(i => new PixelRect(50 * i, 100, 400, 300))];
        var frames = Arranged(new ArrangeAction(8, 3), windows);
        Assert.Equal(new PixelRect(960, 25, 480, 292), frames[1]);
        Assert.Equal(new PixelRect(960, 317, 480, 583), frames[0]);
        Assert.All(frames.Skip(2), f => Assert.Contains(f!.Value.Height, new[] { 291, 292 }));
    }

    [Fact]
    public void FourWindowsInThreeColumnsTheLastColumnHasOneToo()
    {
        PixelRect[] windows = [.. new[] { 1, 0, 2, 3 }.Select(i => new PixelRect(100 + 200 * i, 100, 400, 300))];
        Assert.Equal([new PixelRect(480, 25, 480, 875), new PixelRect(0, 25, 480, 438), new PixelRect(0, 463, 480, 437), new PixelRect(960, 25, 480, 875)],
            Arranged(new ArrangeAction(4, 3), windows));
    }

    [Fact]
    public void FewerWindowsThanCellsLeaveTheLeftAndBottomEmpty()
    {
        Assert.Equal([Right], Arranged(Small));
        Assert.Equal([new PixelRect(960, 25, 480, 875), new PixelRect(480, 25, 480, 875)], Arranged(new ArrangeAction(3, 3), [Small, Small]));
        Assert.Equal([Left, TopRight], Arranged(new ArrangeAction(3), [Small, Small]));
    }

    [Fact]
    public void WindowsPastTheCountAreLeftAlone() => Assert.Null(Arranged(Small, Small, Small)[2]);

    [Fact]
    public void AllArrangesUpToTheLimit()
    {
        var six = Enumerable.Repeat(Small, 6).ToArray();
        var four = Arranged(new ArrangeAction(null), six);
        Assert.Equal(4, four.Count(f => f is not null));
        Assert.Equal(TopRight, four[0]);
        Assert.Equal([Wide], Arranged(new ArrangeAction(null), [Small]));
        Assert.Equal([Left, TopRight, BottomRight], Arranged(new ArrangeAction(null), six[..3]));
        Assert.Equal([480, 480, 480], Arranged(new ArrangeAction(null), six[..3], minCell: new(3, 6)).Select(f => f!.Value.Width));
        Assert.Equal(16, Arranged(new ArrangeAction(null), Enumerable.Repeat(Small, 20).ToArray(), minCell: new(3, 3)).Count(f => f is not null));
    }

    [Fact]
    public void AnAutomaticLayoutIsRowsOnATallDisplay()
    {
        Assert.Equal([new PixelRect(0, 0, 1080, 960), new PixelRect(540, 960, 540, 960), new PixelRect(0, 960, 540, 960)],
            Arranged(new ArrangeAction(3), [Small, Small, Small], usable: Tall));
        Assert.Equal(new PixelRect(540, 0, 540, 1920), Arranged(new ArrangeAction(Layout: "columns"), [Small, Small], usable: Tall)[0]);
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(1512)]
    [InlineData(1727)]
    [InlineData(3440)]
    [InlineData(1001)]
    public void AnyGridFillsTheAreaAndStaysWhenRunAgain(int width)
    {
        var usable = new PixelRect(0, 0, width, 901);
        for (var count = 2; count <= 8; count++)
            for (var groups = 1; groups <= count; groups++)
                foreach (var layout in new[] { "columns", "rows" })
                {
                    var action = new ArrangeAction(count, groups, layout);
                    var start = Arranged(action, Enumerable.Repeat(Small, count).ToArray(), usable: usable).OfType<PixelRect>().ToList();
                    for (var focused = 0; focused < count; focused++)
                    {
                        var windows = start.ToList();
                        var f = windows[focused];
                        windows.RemoveAt(focused);
                        windows.Insert(0, f);
                        var cells = Arranged(action, [.. windows], usable: usable).OfType<PixelRect>().ToArray();
                        var areas = cells.Select(c => (long)c.Width * c.Height).ToList();
                        Assert.Equal(count, cells.Length);
                        Assert.Equal((long)width * 901, areas.Sum());
                        // On steps, the leftover steps go from the left or top, so the focused window may get one step less.
                        Assert.True(areas[0] >= areas.Max() - ((long)width * 901 / 12 * 2 + 1), $"{count} in {groups}, {layout}");
                        Assert.Equal(cells.Cast<PixelRect?>(), Arranged(action, cells, usable: usable));
                    }
                }
    }

    [Fact]
    public void ItReadsWritesAndPlans()
    {
        var family = ActionRegistry.Standard.Family("window.arrange")!;
        var all = new ConfigReader(ActionRegistry.Standard).ReadAction("""{ "type": "window.arrange", "count": "all", "groups": 3, "layout": "rows" }""", "a");
        Assert.Equal(new ArrangeAction(null, 3, "rows"), all);
        Assert.Equal("""{ "type": "window.arrange", "count": "all", "groups": 3, "layout": "rows" }""", ConfigWriter.Action(all, []));
        Assert.Equal("""{ "type": "window.arrange" }""", ConfigWriter.Action(new ArrangeAction(), []));
        Assert.Equal(new ActionPlan.Window(new WindowCommand.Arrange(new ArrangeAction(3))), family.Plan(new ArrangeAction(3), PlanContext.Current));
    }

    [Fact]
    public void TheLimitsAreCheckedAndWrittenOnlyWhenChanged()
    {
        const string start = """{ "version": 1, "entries": [ { "keys": "Ctrl+Alt+K", "title": "K", "action": "window-arrange" } ]""";
        var plain = ConfigLoader.Load(start + " }").Loaded!.Config;
        Assert.DoesNotContain("windows", ConfigWriter.Write(plain));
        var cell = ConfigLoader.Load(start + """, "windows": { "minCell": { "across": 4, "down": 6 } } }""").Loaded!.Config;
        Assert.Equal(new StepCount(4, 6), cell.Windows.MinCell);
        Assert.Contains("""  "windows": { "minCell": { "across": 4, "down": 6 } }""", ConfigWriter.Write(cell));
        Assert.Contains(ConfigLoader.Load(start + """, "windows": { "maxRows": 9 } }""").Errors, e => e.Rule == Rule.BadWindowLimit);
        Assert.Contains(ConfigLoader.Load(start + """, "windows": { "maxColumns": 0 } }""").Errors, e => e.Rule == Rule.BadWindowLimit);
        Assert.Contains(ConfigLoader.Load(start + """, "windows": { "minCell": { "across": 97, "down": 6 } } }""").Errors, e => e.Rule == Rule.BadWindowLimit);
        Assert.Contains(ConfigLoader.Load(start + """, "windows": { "displays": { "3840×1080": { } } } }""").Errors, e => e.Rule == Rule.BadDisplayKey);
        Assert.Contains(ConfigLoader.Load(start + """, "windows": { "apps": { "Code.exe": { "minHeight": -1 } } } }""").Errors, e => e.Rule == Rule.NegativeWindowDistance);
    }

    [Fact]
    public void TheRetiredLimitsLoadWithAWarningAndAreDroppedWhenSaved()
    {
        const string json = """{ "version": 1, "windows": { "maxColumns": 3 }, "entries": [ { "keys": "Ctrl+Alt+K", "title": "K", "action": "window-arrange" } ] }""";
        var loaded = ConfigLoader.Load(json).Loaded!;
        Assert.Equal(3, loaded.Config.Windows.MaxColumns);
        Assert.Equal([(Rule.RetiredSetting, "maxColumns")], loaded.Warnings.Select(w => (w.Rule, w.Subject)));
        Assert.DoesNotContain("windows", ConfigWriter.Write(loaded.Config));
    }

    [Fact]
    public void DisplaysAndEachAppsSmallestSizeReadAndWriteDefaultsLeftOut()
    {
        const string windows = """
  "windows": {
    "minCell": { "across": 4, "down": 6 },
    "displays": { "3840x1080": { "steps": { "across": 36, "down": 12 } }, "1512x982": { } },
    "apps": { "Resolve.exe": { "focus": true, "swap": true, "arrange": true, "minWidth": 1600 } }
  }
""";
        var config = ConfigLoader.Load($$"""{ "version": 1, {{windows}}, "entries": [ { "keys": "Ctrl+Alt+K", "title": "K", "action": "window-tidy" } ] }""").Loaded!.Config;
        Assert.Equal(new DisplaySettings(new StepCount(36, 12)), config.Windows.Display("3840x1080"));
        Assert.Equal(1600, config.Windows.Apps[0].Value.MinWidth);
        var written = ConfigWriter.Write(config);
        Assert.Contains("""{ "3840x1080": { "steps": { "across": 36, "down": 12 } } }""", written);
        Assert.Contains("""{ "focus": true, "swap": true, "arrange": true, "minWidth": 1600 }""", written);
        Assert.DoesNotContain("1512x982", written);
    }

    private static readonly Screen UltraWide = new(new(0, 0, 7680, 2160), new(0, 0, 7680, 2120), 2), Laptop = new(new(0, 0, 3024, 1964), new(0, 0, 3024, 1900), 2);

    private static (int Columns, int Rows) Limits(WindowSettings settings, Screen screen)
    {
        StepCount steps = DisplaySteps.Steps(settings, screen), cell = DisplaySteps.MinCell(settings, screen);
        return (Math.Max(1, steps.Across / Math.Min(cell.Across, steps.Across)), Math.Max(1, steps.Down / Math.Min(cell.Down, steps.Down)));
    }

    [Fact]
    public void StepsComeFromTheDisplaysSettingsOrTheGuessAndMinCellSetsTheLimits()
    {
        Assert.Equal("3840x1080", DisplayKey.For(UltraWide));
        Assert.Equal(new StepCount(36, 12), DisplaySteps.Guess(3840, 1080));
        Assert.Equal(new StepCount(24, 12), DisplaySteps.Guess(3440, 1440));
        Assert.Equal(new StepCount(12, 12), DisplaySteps.Guess(1920, 1080));
        Assert.Equal(new StepCount(12, 24), DisplaySteps.Guess(1080, 2560));
        var settings = new WindowSettings { Displays = [new("3840x1080", new DisplaySettings(MinCell: new StepCount(4, 6)))] };
        Assert.Equal((9, 2), Limits(settings, UltraWide));
        Assert.Equal((2, 2), Limits(settings, Laptop));
        Assert.Equal((6, 2), Limits(new WindowSettings(), UltraWide));
        settings = settings with { Displays = [.. settings.Displays, new("1512x982", new DisplaySettings(new StepCount(24, 12)))] };
        Assert.Equal((4, 2), Limits(settings, Laptop));
        // A smallest cell larger than the steps counts as all of them.
        Assert.Equal((1, 1), Limits(new WindowSettings { MinCell = new StepCount(96, 96) }, Laptop));
        Assert.True(DisplayKey.IsValid("3840x1080"));
        Assert.False(DisplayKey.IsValid("wide"));
        Assert.False(DisplayKey.IsValid("0x1080"));
        Assert.False(DisplayKey.IsValid("3840X1080"));
    }

    [Fact]
    public void CellsLandOnStepsTheLeftoverStepsOneEachFromTheLeft()
    {
        // 1001 pixels in 12 steps: 7 columns get 2, 2, 2, 2, 2, 1, 1 steps.
        var usable = new PixelRect(0, 0, 1001, 900);
        var frames = Arranged(new ArrangeAction(7, 7), [.. Enumerable.Range(0, 7).Select(i => new PixelRect(100 * i, 0, 200, 200))],
            minCell: new(1, 1), usable: usable).OfType<PixelRect>();
        Assert.Equal(new[] { 0, 2, 4, 6, 8, 10, 11 }.Select(s => (int)Math.Round(s / 12.0 * 1001, MidpointRounding.AwayFromZero)), frames.Select(f => f.X).Order());
        // Fewer steps than columns: equal columns.
        var few = Arranged(new ArrangeAction(3, 3), [Small, Small, Small], steps: new(2, 1), usable: usable).Select(f => f!.Value.Width);
        Assert.All(few, w => Assert.True(Math.Abs(w - 1001 / 3.0) < 1));
    }

    [Fact]
    public void AnAppsSmallestWidthTakesRoomFromTheOtherColumnsWhichKeepMinCell()
    {
        var usable = new PixelRect(0, 0, 3840, 1080);
        PixelRect[] windows = [.. Enumerable.Range(0, 3).Select(i => new PixelRect(1000 * i, 0, 800, 800))];
        StepCount cell = new(4, 6);
        Assert.Equal([1280, 1280, 1280], Arranged(new ArrangeAction(3, 3), windows, cell, usable: usable).Select(f => f!.Value.Width));
        // The focused window needs 1600 pixels, 15 steps: the others share 21, 11 and 10.
        var wider = Arranged(new ArrangeAction(3, 3), windows, cell, usable: usable, minimums: [(1600, 0)]);
        Assert.Equal((0, 1600), (wider[0]!.Value.X, wider[0]!.Value.Width));
        Assert.Equal((1600, 3840), (wider[1]!.Value.X, wider[2]!.Value.Right));
        // 3000 pixels leaves less than minCell for the others: fewer columns.
        var fewer = Arranged(new ArrangeAction(3, 3), windows, cell, usable: usable, minimums: [(3000, 0)]);
        Assert.True(fewer[0]!.Value.Width >= 3000);
        Assert.Equal(2, fewer.Select(f => f!.Value.X).Distinct().Count());
        // Wider than the display: the whole width.
        Assert.Equal(3840, Arranged(new ArrangeAction(), windows[..2], cell, usable: usable, minimums: [(5000, 0)])[0]!.Value.Width);
    }
}
