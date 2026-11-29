using UnnamedManager.Core.Config;
using UnnamedManager.Core.Windows;
using Xunit;

namespace UnnamedManager.Core.Tests;

/// Tidy Windows and Undo Layout (spec v24, S-114, S-115). The layout tests are ported from
/// the Mac's TidyLayoutTests, so both apps tidy the same windows the same way; the real
/// layouts come from the Mac's preview on a 43" display.
public class TidyTests
{
    /// A 57" display at 3840 by 1080, with a 25 pixel bar at the top.
    private static readonly PixelRect Wide = new(0, 25, 3840, 1055);
    private static readonly StepCount Steps = new(36, 12);
    /// The 43" display the Mac's preview first ran on, 2026-11-27.
    private static readonly PixelRect Square = new(0, 30, 3840, 2130);

    private static TidyLayout.Result Tidy(PixelRect[] windows, PixelRect? usable = null, StepCount? steps = null,
        (int, int)[]? minimums = null, StepCount? minCell = null) =>
        TidyLayout.Tidy(usable ?? Wide, steps ?? Steps, windows, minimums, minCell);

    [Fact]
    public void ALineMayCrossAQuarterOfAWindowAtLeastHalfAStepAndAtMostOne()
    {
        Assert.Equal(80, TidyLayout.Allowance(100, 160));
        Assert.Equal(100, TidyLayout.Allowance(400, 160));
        Assert.Equal(160, TidyLayout.Allowance(2000, 160));
    }

    [Fact]
    public void ThreeWindowsRoughlyInThirdsMeetAtTheCuts()
    {
        var plan = Tidy([new(300, 60, 1000, 900), new(1200, 30, 1400, 1000), new(2700, 40, 1100, 1030)]);
        Assert.Equal(2, plan.Cuts.Count);
        Assert.Empty(plan.Shared);
        var (a, b, c) = (plan.Frames[0], plan.Frames[1], plan.Frames[2]);
        Assert.Equal(a.Right, b.X);
        Assert.Equal(b.Right, c.X);
        // The layout has cuts, so the margin at the display's edge closes.
        Assert.Equal(0, a.X);
        Assert.Equal(3840, c.Right);
    }

    [Fact]
    public void TheSpecsExampleSplitsTwoWindowsAtTheStepNearestTheirMiddle()
    {
        // A terminal from 0 to 1300 and a browser from 1200 to 2600: they meet at 1280.
        var plan = Tidy([new(0, 25, 1300, 1055), new(1200, 25, 1400, 1055)]);
        Assert.Equal(1280, plan.Frames[0].Right);
        Assert.Equal(1280, plan.Frames[1].X);
    }

    [Fact]
    public void ASliverOverANeighborStillSplitsAWindowPutOnTopDoesnt()
    {
        PixelRect terminal = new(0, 25, 1300, 1055), browser = new(1200, 25, 2640, 1055), notes = new(2200, 200, 700, 500);
        var plan = Tidy([notes, terminal, browser]);
        Assert.Single(plan.Cuts);
        Assert.Equal([0, 2], Assert.Single(plan.Shared));
        // The browser fills its side; the notes window stays small, on steps.
        Assert.Equal(plan.Frames[1].Right, plan.Frames[2].X);
        Assert.Equal(3840, plan.Frames[2].Right);
        Assert.True(plan.Frames[0].Width < 800);
    }

    [Fact]
    public void AMarginAtTheDisplaysEdgeClosesOnceTheresACut()
    {
        var plan = Tidy([new(0, 25, 1900, 1055), new(1950, 300, 1890, 780)]);
        Assert.Equal(25, plan.Frames[1].Y);
        Assert.Equal(plan.Frames[0].Right, plan.Frames[1].X);
    }

    [Fact]
    public void ALoneWindowInTheLeftHalfStaysThere() =>
        Assert.Equal(new PixelRect(0, 25, 1920, 1055), Tidy([new(10, 40, 1900, 1030)]).Frames[0]);

    [Fact]
    public void AColumnOfTwoStackedWindowsBesideATallOne()
    {
        var plan = Tidy([new(0, 25, 1250, 500), new(20, 560, 1200, 500), new(1300, 25, 2540, 1055)]);
        Assert.Equal(TidyLayout.Axis.Vertical, plan.Cuts[0].Axis);
        Assert.Equal(TidyLayout.Axis.Horizontal, plan.Cuts[^1].Axis);
        Assert.Equal(plan.Frames[0].Bottom, plan.Frames[1].Y);
        Assert.Equal(plan.Frames[0].Right, plan.Frames[2].X);
        Assert.Equal(plan.Frames[1].Right, plan.Frames[2].X);
    }

    [Fact]
    public void AWindowInFrontOfBothHalvesFloatsOutOfTheCut()
    {
        PixelRect ghostty = new(2290, 1124, 1062, 957), claude = new(760, 561, 2552, 1412), right = new(1928, 38, 1904, 2114), left = new(8, 38, 1904, 2114);
        var plan = Tidy([ghostty, claude, right, right, right, left], Square, new(12, 12));
        Assert.Equal(TidyLayout.Axis.Vertical, plan.Cuts[0].Axis);
        Assert.Equal([1], plan.Floating);
        // The halves stay halves; Claude stays exactly where it is.
        Assert.Equal(new PixelRect(0, 30, 1920, 2130), plan.Frames[5]);
        Assert.Equal(new PixelRect(1920, 30, 1920, 2130), plan.Frames[2]);
        Assert.Equal(claude, plan.Frames[1]);
    }

    [Fact]
    public void AWindowBehindOthersStillStopsALine()
    {
        var plan = Tidy([new(200, 100, 600, 400), new(2600, 100, 600, 400), new(100, 40, 3600, 1000)]);
        Assert.Empty(plan.Cuts);
        Assert.Empty(plan.Floating);
    }

    [Fact]
    public void TwoWindowsThatOverlapALittleAreSplitHalfwayBetween()
    {
        var plan = Tidy([new(2753, 1174, 1062, 957), new(11, 967, 1438, 1170), new(1461, 32, 1057, 1354), new(8, 38, 1292, 1141),
            new(1560, 1431, 734, 679), new(2732, 191, 1088, 914)], Square, new(12, 12));
        Assert.Empty(plan.Shared);
        Assert.Empty(plan.Floating);
        Assert.Equal(5, plan.Cuts.Count);
        Assert.Equal(plan.Frames[3].Bottom, plan.Frames[1].Y);
    }

    [Fact]
    public void ASmallWindowWedgedBetweenTwoOthersFloatsInsteadOfTakingAStrip()
    {
        PixelRect calculator = new(2245, 1198, 230, 408);
        var plan = Tidy([new(2700, 178, 1115, 1953), new(11, 967, 1511, 1170), calculator, new(1560, 1431, 1100, 679),
            new(1461, 32, 1057, 1354), new(8, 38, 1292, 1141), new(2732, 191, 1088, 914)], Square, new(12, 12));
        Assert.Equal([2], plan.Floating);
        Assert.Equal(calculator, plan.Frames[2]);
        Assert.Equal(plan.Frames[4].Bottom, plan.Frames[3].Y);
    }

    [Fact]
    public void ASmallWindowInEmptySpaceFloatsInsteadOfGrowingIntoACell()
    {
        PixelRect calculator = new(2245, 1198, 230, 408);
        var plan = Tidy([new(2697, 1033, 1115, 1104), new(11, 967, 1511, 1170), new(2697, 67, 1088, 914), new(1461, 32, 1057, 922),
            new(8, 38, 1416, 910), calculator, new(1560, 1431, 1100, 679)], Square, new(12, 12));
        Assert.Equal([5], plan.Floating);
        Assert.Equal(calculator, plan.Frames[5]);
        Assert.Equal(plan.Frames[3].Bottom, plan.Frames[6].Y);
    }

    [Fact]
    public void TidyingATidyLayoutChangesNothing()
    {
        var once = Tidy([new(300, 60, 1000, 900), new(1200, 30, 1400, 1000), new(2200, 200, 700, 500), new(2700, 40, 1100, 1030)]).Frames;
        Assert.Equal(once, Tidy([.. once]).Frames);
    }

    [Fact]
    public void ACutMovesAwayFromAnAppsSmallestWidthWhileTheOtherSideKeepsMinCell()
    {
        PixelRect[] halves = [new(0, 25, 1920, 1055), new(1920, 25, 1920, 1055)];
        // The left window needs 2400 pixels, 23 steps: the cut moves right, leaving 13.
        var wider = Tidy(halves, minimums: [(2400, 0), (0, 0)], minCell: new(6, 6));
        Assert.Equal(new StepCount(36, 12), Steps);
        Assert.Equal((int)Math.Round(23 * 3840 / 36.0, MidpointRounding.AwayFromZero), wider.Frames[0].Right);
        // 3500 pixels would leave the right window less than minCell: the cut stays.
        Assert.Equal(1920, Tidy(halves, minimums: [(3500, 0), (0, 0)], minCell: new(6, 6)).Frames[0].Right);
    }

    // The action, through WindowControl.

    private static WindowControl Control(FakeWindowSystem fake, WindowSettings? settings = null) =>
        new(fake, () => settings ?? new WindowSettings { Gap = 0 });

    private static FakeWindowSystem TwoRoughHalves()
    {
        var fake = new FakeWindowSystem();
        fake.Add(1, new(30, 40, 1000, 900));
        fake.Add(2, new(900, 20, 990, 1000));
        return fake;
    }

    [Fact]
    public void TwoRoughHalvesMeetAtTheMiddleWithTheGapAndFocusStays()
    {
        var fake = TwoRoughHalves();
        var control = Control(fake, new WindowSettings { Gap = 8 });
        Assert.Null(control.Run(new WindowCommand.Tidy()));
        Assert.Equal(new PixelRect(8, 8, 948, 1016), fake.Windows[1].Frame);
        Assert.Equal(new PixelRect(964, 8, 948, 1016), fake.Windows[2].Frame);
        Assert.Equal(2, fake.Front);
        // Tidying again moves nothing, and keeps the undo there was.
        Assert.Null(control.Run(new WindowCommand.Tidy()));
        Assert.Equal(new PixelRect(964, 8, 948, 1016), fake.Windows[2].Frame);
        Assert.Null(control.Run(new WindowCommand.UndoLayout()));
        Assert.Equal(new PixelRect(900, 20, 990, 1000), fake.Windows[2].Frame);
    }

    [Fact]
    public void TidyLeavesOutAppsThatArentArrangedAndFailsWithNoWindow()
    {
        var fake = TwoRoughHalves();
        fake.Add(3, new(500, 100, 400, 400)).App = "Calculator";
        var control = Control(fake, new WindowSettings { Gap = 0, Apps = [new("Calculator.exe", new AppRules(Arrange: false))] });
        Assert.Null(control.Run(new WindowCommand.Tidy()));
        Assert.Equal(new PixelRect(500, 100, 400, 400), fake.Windows[3].Frame);
        Assert.Equal(960, fake.Windows[2].Frame.X);
        var empty = new FakeWindowSystem { FrontAppName = "The desktop" };
        Assert.Equal("No window to tidy.", Control(empty).Run(new WindowCommand.Tidy())?.Message);
    }

    [Fact]
    public void UndoLayoutPutsBackWhatTidyMovedAndAgainPutsTheLayoutBack()
    {
        var fake = TwoRoughHalves();
        var control = Control(fake);
        var nothing = control.Run(new WindowCommand.UndoLayout());
        Assert.Equal(("Nothing to undo.", true), (nothing?.Message, nothing?.Alerts));
        Assert.Null(control.Run(new WindowCommand.Tidy()));
        PixelRect left = fake.Windows[1].Frame, right = fake.Windows[2].Frame;
        Assert.Null(control.Run(new WindowCommand.UndoLayout()));
        Assert.Equal(new PixelRect(30, 40, 1000, 900), fake.Windows[1].Frame);
        Assert.Equal(new PixelRect(900, 20, 990, 1000), fake.Windows[2].Frame);
        Assert.Null(control.Run(new WindowCommand.UndoLayout()));
        Assert.Equal((left, right), (fake.Windows[1].Frame, fake.Windows[2].Frame));
    }

    [Fact]
    public void AWindowMovedSinceStaysAndAClosedOneIsSkipped()
    {
        var fake = TwoRoughHalves();
        fake.Add(3, new(1400, 600, 400, 300));
        var control = Control(fake);
        Assert.Null(control.Run(new WindowCommand.Arrange(new ArrangeAction(3))));
        fake.SetFrame(new WindowRef(1), new(100, 100, 500, 500));
        fake.Remove(2);
        Assert.Null(control.Run(new WindowCommand.UndoLayout()));
        Assert.Equal(new PixelRect(100, 100, 500, 500), fake.Windows[1].Frame);
        Assert.Equal(new PixelRect(1400, 600, 400, 300), fake.Windows[3].Frame);
        // Only window 3 is left to undo; once it's moved too, there's nothing.
        fake.SetFrame(new WindowRef(3), new(0, 0, 300, 300));
        Assert.Equal("Nothing to undo.", control.Run(new WindowCommand.UndoLayout())?.Message);
    }

    [Fact]
    public void ALayoutThatMovesNothingKeepsTheUndoThereWas()
    {
        var fake = TwoRoughHalves();
        var control = Control(fake);
        Assert.Null(control.Run(new WindowCommand.Tidy()));
        Assert.Null(control.Run(new WindowCommand.Tidy()));
        Assert.Null(control.Run(new WindowCommand.UndoLayout()));
        Assert.Equal(new PixelRect(30, 40, 1000, 900), fake.Windows[1].Frame);
    }

    [Fact]
    public void TidyAndUndoReadWriteAndAreBuiltIn()
    {
        var reader = new ConfigReader(ActionRegistry.Standard);
        Assert.Equal(new TidyAction(), reader.ReadAction("""{ "type": "window.tidy" }""", "a"));
        Assert.Equal(new UndoLayoutAction(), reader.ReadAction("""{ "type": "window.undo" }""", "a"));
        Assert.Equal("""{ "type": "window.undo" }""", ConfigWriter.Action(new UndoLayoutAction(), []));
        Assert.Equal(new TidyAction(), BuiltInActions.Action("window-tidy"));
        Assert.Equal(new UndoLayoutAction(), BuiltInActions.Action("window-undo"));
        Assert.Null(BuiltInActions.Action("window-tidy-2"));
        Assert.Equal(new ActionPlan.Window(new WindowCommand.UndoLayout()),
            ActionRegistry.Standard.Family("window.undo")!.Plan(new UndoLayoutAction(), PlanContext.Current));
    }
}
