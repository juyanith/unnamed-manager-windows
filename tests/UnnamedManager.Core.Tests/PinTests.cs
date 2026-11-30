using UnnamedManager.Core.Config;
using UnnamedManager.Core.Windows;
using Xunit;

namespace UnnamedManager.Core.Tests;

/// Pin Window, the edge strip, borders and dimming (S-117, S-118, S-119, spec v25 and v26).
public class PinTests
{
    // The edge strip, with the Mac app's numbers: a 1440 by 900 display without the menu
    // bar, 12 by 12 steps of 120 by about 73 pixels.

    private static readonly PixelRect Usable = new(0, 25, 1440, 875);

    private static EdgeStrip.Result Strip(params PixelRect[] pinned) => EdgeStrip.Area(Usable, new StepCount(12, 12), pinned);

    [Fact]
    public void AWindowDownTheLeftSideTakesAStripRoundedOutToTheNextStep()
    {
        var result = Strip(new PixelRect(0, 25, 340, 875));
        Assert.Equal(new PixelRect(360, 25, 1080, 875), result.Area);
        Assert.Equal([0], result.Strips);
        Assert.Empty(result.Floating);
        Assert.Equal(new StepCount(9, 12), EdgeStrip.StepsLeft(Usable, new StepCount(12, 12), result.Area));
    }

    [Fact]
    public void WithinOneStepOfTheSideAndOfEachEndStillCountsFurtherDoesnt()
    {
        Assert.Equal(480, Strip(new PixelRect(100, 80, 300, 760)).Area.X);
        Assert.Equal([0], Strip(new PixelRect(130, 25, 300, 875)).Floating);
        Assert.Equal([0], Strip(new PixelRect(0, 25, 300, 700)).Floating);
    }

    [Fact]
    public void AWindowAlongTheBottomTakesAStripThereAndOneInTheMiddleFloats()
    {
        var bottom = Strip(new PixelRect(0, 700, 1440, 200)).Area;
        Assert.True(bottom.Y == 25 && bottom.Bottom < 700 && bottom.Width == 1440, $"{bottom}");
        Assert.Equal([0], Strip(new PixelRect(400, 200, 600, 400)).Floating);
    }

    [Fact]
    public void StripsAreTakenOneAtATime()
    {
        var sides = Strip(new PixelRect(0, 25, 340, 875), new PixelRect(1100, 25, 340, 875));
        Assert.Equal(new PixelRect(360, 25, 720, 875), sides.Area);
        Assert.Equal([0, 1], sides.Strips);
        // The bottom window only needs to cover what the left strip leaves.
        var corner = Strip(new PixelRect(0, 25, 340, 875), new PixelRect(360, 700, 1080, 200));
        Assert.True(corner.Area.X == 360 && corner.Area.Bottom < 700, $"{corner.Area}");
        Assert.Equal([0, 1], corner.Strips);
    }

    [Fact]
    public void AStripThatWouldLeaveLessThanAStepFloats() =>
        Assert.Equal([0], Strip(new PixelRect(0, 25, 1400, 875)).Floating);

    [Fact]
    public void TheToggleTakesOffEveryPartNamedOtherwisePutsThemOn()
    {
        Assert.Equal(PinParts.Both, PinScope.Toggled(PinParts.None, "both"));
        Assert.Equal(PinParts.Both, PinScope.Toggled(PinParts.Position, "both"));
        Assert.Equal(PinParts.None, PinScope.Toggled(PinParts.Both, "both"));
        Assert.Equal(PinParts.Space, PinScope.Toggled(PinParts.Both, "position"));
        Assert.Equal(PinParts.None, PinScope.Toggled(PinParts.Space, "space"));
    }

    // The action and the settings.

    private static LoadResult Load(string windows, string action = "window-pin", string actions = "{}") => ConfigLoader.Load(
        $$"""{ "version": 1, "windows": {{windows}}, "entries": [ { "keys": "Ctrl+Alt+P", "title": "Pin", "action": "{{action}}" } ], "actions": {{actions}} }""");

    private static string? Rule(string windows) => Load(windows) is { IsValid: false } r ? r.Errors[0].Rule : null;

    [Fact]
    public void PinWindowReadsWritesAndPlansAndHasItsBuiltInNames()
    {
        var loaded = Load("{}", "p", """{ "p": { "type": "window.pin", "pin": "position" } }""").Loaded!;
        var action = loaded.Config.Action("p")!;
        Assert.Equal("""{ "type": "window.pin", "pin": "position" }""", ConfigWriter.Action(action, []));
        Assert.Equal("""{ "type": "window.pin" }""", ConfigWriter.Action(new PinAction(), []));
        Assert.Equal(new ActionPlan.Window(new WindowCommand.Pin("position")), ActionRegistry.Standard.Family("window.pin")!.Plan(action, PlanContext.Current));
        Assert.Equal(["window-pin", "window-pin-space", "window-pin-position"],
            BuiltInActions.Entries().Select(e => e.Name).Where(n => n.StartsWith("window-pin")));
        Assert.Equal(new PinAction("both"), BuiltInActions.Action("window-pin-both"));
        Assert.Null(BuiltInActions.Action("window-pin-all"));
        Assert.Equal("Pin Window: Its desktop", BuiltInActions.Label(new PinAction("space")));
        Assert.Equal("bad-window-value", Load("{}", "p", """{ "p": { "type": "window.pin", "pin": "all" } }""").Errors[0].Rule);
    }

    [Fact]
    public void ColorsAreAHashAndSixOrEightHexDigits()
    {
        Assert.Equal(((byte)255, (byte)149, (byte)0, (byte)255), BorderSettings.Components("#FF9500"));
        Assert.Equal((byte)128, BorderSettings.Components("#ff950080")?.A);
        foreach (var bad in new[] { "orange", "#F90", "FF9500", "#FF95001", "#GG9500", "#FF 950" }) Assert.Null(BorderSettings.Components(bad));
        Assert.Equal("#FF000080", BorderSettings.Hex(255, 0, 0, 128));
        Assert.Equal("#0A84FF", BorderSettings.Hex(10, 132, 255));
    }

    [Fact]
    public void BordersDimmingAndAnAppsBorderRuleReadAndWriteWithDefaultsLeftOut()
    {
        const string windows = """{ "apps": { "Video.exe": { "focus": true, "swap": true, "arrange": true, "border": false } }, "border": { "width": 3, "radius": 12, "pinned": "#FF000080" }, "dim": 0.15 }""";
        var config = Load(windows).Loaded!.Config;
        Assert.Equal(new BorderSettings(3, 12, null, "#FF000080"), config.Windows.Border);
        Assert.Equal(0.15, config.Windows.Dim);
        Assert.False(config.Windows.ShowsBorder(new FrontApp(@"C:\Apps\Video.exe", null, "Video")));
        Assert.True(config.Windows.ShowsBorder(new FrontApp(@"C:\Apps\Other.exe", null, "Other")));
        var written = ConfigWriter.Write(config);
        Assert.Contains("\"windows\": " + windows, written);
        Assert.False(new WindowSettings().Border.IsOn);
        Assert.Equal(0, new WindowSettings().Dim);
        // Every field at its default writes no border at all, and an app's border only when false.
        Assert.DoesNotContain("border", ConfigWriter.Write(Load("""{ "border": {}, "dim": 0, "apps": { "A.exe": { "border": true } } }""").Loaded!.Config));
    }

    [Fact]
    public void ABadColorADimOutsideZeroToOneAndANegativeWidthHaveTheirRules()
    {
        Assert.Equal("bad-color", Rule("""{ "border": { "pinned": "orange" } }"""));
        Assert.Equal("bad-color", Rule("""{ "border": { "focused": "#F90" } }"""));
        Assert.Equal("bad-dim", Rule("""{ "dim": 1.5 }"""));
        Assert.Equal("bad-dim", Rule("""{ "dim": -0.1 }"""));
        Assert.Equal("negative-window-distance", Rule("""{ "border": { "width": -1 } }"""));
        Assert.Equal("negative-window-distance", Rule("""{ "border": { "radius": -1 } }"""));
        Assert.Equal("unknown-field", Rule("""{ "border": { "color": "#FF9500" } }"""));
        Assert.Equal("wrong-type", Rule("""{ "apps": { "A.exe": { "border": "no" } } }"""));
        Assert.Null(Rule("""{ "border": { "width": 4 }, "dim": 1 }"""));
    }

    [Fact]
    public void ABordersPlaceReadsAndWritesBelowIsLeftOutAndAnotherValueIsBadBorderValue()
    {
        var config = Load("""{ "border": { "width": 4, "place": "above" } }""").Loaded!.Config;
        Assert.True(config.Windows.Border.IsAbove);
        Assert.Contains("""{ "border": { "width": 4, "place": "above" } }""", ConfigWriter.Write(config));
        Assert.False(new BorderSettings().IsAbove);
        Assert.Equal("bad-border-value", Rule("""{ "border": { "place": "under" } }"""));
        Assert.Null(Rule("""{ "border": { "place": "below" } }"""));
        Assert.DoesNotContain("place", ConfigWriter.Write(Load("""{ "border": { "width": 4, "place": "below" } }""").Loaded!.Config));
    }

    // Through WindowControl, on a 1920 by 1080 display with a 1032-pixel work area: 12 by 12
    // steps of 160 by 86 pixels.

    private static WindowControl Control(FakeWindowSystem fake, WindowSettings? settings = null) =>
        new(fake, () => settings ?? new WindowSettings { Gap = 0 });

    [Fact]
    public void AWindowPinnedInPlaceDoesntMoveForPlaceFillOrSwapButStillMinimizes()
    {
        var fake = new FakeWindowSystem();
        fake.Add(2, new(1000, 100, 500, 500));
        fake.Add(1, new(100, 100, 500, 500));
        var control = Control(fake);
        Assert.Null(control.Run(new WindowCommand.Pin("position")));
        Assert.Equal(PinParts.Position, control.PinPartsOf(new WindowRef(1)));
        var placed = control.Run(new WindowCommand.Place(PlaceAction.PresetFrame("rightHalf")));
        Assert.Equal((WindowControl.PinnedInPlaceMessage, true), (placed?.Message, placed?.Alerts));
        Assert.Equal(WindowControl.PinnedInPlaceMessage, control.Run(new WindowCommand.Fill(true))?.Message);
        Assert.Equal(WindowControl.PinnedInPlaceMessage, control.Run(new WindowCommand.Swap("right"))?.Message);
        Assert.Equal(new PixelRect(100, 100, 500, 500), fake.Windows[1].Frame);
        // Swapping with it from the other window fails too.
        fake.Click(2);
        Assert.Equal(WindowControl.PinnedInPlaceMessage, control.Run(new WindowCommand.Swap("left"))?.Message);
        Assert.Equal(new PixelRect(100, 100, 500, 500), fake.Windows[1].Frame);
        fake.Click(1);
        Assert.Null(control.Run(new WindowCommand.Minimize()));
        Assert.True(fake.Windows[1].IsMinimized);
    }

    [Fact]
    public void AWindowPinnedToItsDesktopIsntSentButStillMoves()
    {
        var fake = new FakeWindowSystem { DesktopCount = 2 };
        fake.Add(1, new(100, 100, 500, 500));
        var control = Control(fake);
        Assert.Null(control.Run(new WindowCommand.Pin("space")));
        var sent = control.Run(new WindowCommand.SendToDesktop(SpaceTarget.Of("right"), Follow: true));
        Assert.Equal((WindowControl.PinnedToDesktopMessage, true), (sent?.Message, sent?.Alerts));
        Assert.Equal(0, fake.Windows[1].Desktop);
        Assert.Null(control.Run(new WindowCommand.Place(PlaceAction.PresetFrame("leftHalf"))));
        Assert.Equal(0, fake.Windows[1].Frame.X);
    }

    [Fact]
    public void ThePinToggleAndNoWindowToPin()
    {
        var fake = new FakeWindowSystem();
        fake.Add(1, new(100, 100, 500, 500));
        var control = Control(fake);
        control.Run(new WindowCommand.Pin("both"));
        control.Run(new WindowCommand.Pin("position"));
        Assert.Equal(PinParts.Space, control.PinPartsOf(new WindowRef(1)));
        control.Run(new WindowCommand.Pin("both"));
        Assert.Equal(PinParts.Both, control.PinPartsOf(new WindowRef(1)));
        control.Run(new WindowCommand.Pin("both"));
        Assert.Equal(PinParts.None, control.PinPartsOf(new WindowRef(1)));
        // A pin lasts as long as its window.
        control.Run(new WindowCommand.Pin("both"));
        fake.Remove(1);
        Assert.Empty(control.Pinned());
        Assert.Equal("The desktop has no window to pin.", Control(new FakeWindowSystem { FrontAppName = "The desktop" }).Run(new WindowCommand.Pin("both"))?.Message);
    }

    [Fact]
    public void TidyAndArrangeLeaveAPinnedWindowAndLayOutTheOthersBesideItsStrip()
    {
        var fake = new FakeWindowSystem();
        fake.Add(2, new(1000, 20, 900, 1000));
        fake.Add(3, new(400, 40, 700, 900));
        fake.Add(1, new(0, 0, 300, 1032));
        var control = Control(fake);
        Assert.Null(control.Run(new WindowCommand.Pin("position")));
        Assert.Null(control.Run(new WindowCommand.Tidy()));
        Assert.Equal(new PixelRect(0, 0, 300, 1032), fake.Windows[1].Frame);
        Assert.Equal(new PixelRect(320, 0, 800, 1032), fake.Windows[3].Frame);
        Assert.Equal(new PixelRect(1120, 0, 800, 1032), fake.Windows[2].Frame);
        // Arrange Windows uses the same area, and the focused window, pinned, isn't counted.
        Assert.Null(control.Run(new WindowCommand.Arrange(new ArrangeAction(Count: null))));
        Assert.Equal(new PixelRect(0, 0, 300, 1032), fake.Windows[1].Frame);
        Assert.Equal(320, Math.Min(fake.Windows[2].Frame.X, fake.Windows[3].Frame.X));
        Assert.Equal(1920, Math.Max(fake.Windows[2].Frame.Right, fake.Windows[3].Frame.Right));
    }

    [Fact]
    public void UndoLayoutLeavesAWindowPinnedSinceWhereItIs()
    {
        var fake = new FakeWindowSystem();
        fake.Add(1, new(30, 40, 1000, 900));
        fake.Add(2, new(900, 20, 990, 1000));
        var control = Control(fake);
        Assert.Null(control.Run(new WindowCommand.Tidy()));
        var tidied = fake.Windows[2].Frame;
        Assert.Null(control.Run(new WindowCommand.Pin("position")));
        Assert.Null(control.Run(new WindowCommand.UndoLayout()));
        Assert.Equal(tidied, fake.Windows[2].Frame);
        Assert.Equal(new PixelRect(30, 40, 1000, 900), fake.Windows[1].Frame);
    }
}

public class BorderRingTests
{
    [Fact]
    public void TheRingCoversItsBandAndStopsAtTheWindowsEdge()
    {
        // A 100 by 60 window with a ring of 4 and corners of 8: a 108 by 68 ring window.
        var mask = BorderRing.Coverage(108, 68, 4, 8);
        byte At(int x, int y) => mask[y * 108 + x];
        Assert.Equal(255, At(54, 1));    // the middle of the top band
        Assert.Equal(255, At(1, 34));    // the middle of the left band
        Assert.Equal(0, At(54, 4));      // the window's own top row
        Assert.Equal(0, At(54, 34));     // the window
        Assert.Equal(0, At(0, 0));       // outside the outer corner's curve
        Assert.Equal(255, At(5, 5));     // past the window's rounded corner, the ring fills in
    }
}
