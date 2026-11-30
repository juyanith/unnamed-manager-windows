using System.Runtime.InteropServices;
using UnnamedManager.Actions;
using UnnamedManager.Core.Config;
using UnnamedManager.Core.Windows;

namespace UnnamedManager;

/// Checks both apps run on the code they share: this file is linked into the WPF app's
/// self-test too, so it uses no WinUI or WPF.
public static partial class SelfTest
{
    /// S-082 against windows of the test's own: an owner, a dialog, a popup and a tool window.
    private static async Task CheckDialogsAsync()
    {
        var owner = Create("Unnamed Manager test window", 0, TestWindowStyle.Captioned);
        var popup = Create("", owner, TestWindowStyle.Popup);
        var tool = Create("Palette", owner, TestWindowStyle.Tool);
        var dialog = Create("Unnamed Manager test dialog", owner, TestWindowStyle.Captioned);
        var saved = AppSwitcher.ReadPresence;
        try
        {
            await Task.Delay(200);
            Check("a captioned owned window is a dialog, and its owner a standard window",
                AppSwitcher.KindOf(dialog) == WindowKind.Dialog && AppSwitcher.KindOf(owner) == WindowKind.Standard);
            Check("an owned popup with no caption and a tool window are never candidates",
                AppSwitcher.KindOf(popup) == WindowKind.None && AppSwitcher.KindOf(tool) == WindowKind.None
                && !AppSwitcher.IsCandidate(popup) && !AppSwitcher.IsCandidate(tool));
            Check("a window its dialog hasn't disabled isn't blocked", !AppSwitcher.IsBlocked(owner));

            EnableWindow(owner, false);
            await Task.Delay(100);
            Check("a window a modal dialog disabled stands aside for it", AppSwitcher.IsBlocked(owner));

            // Only the test's windows: the app's own others don't count for this check.
            nint[] mine = [owner, popup, tool, dialog];
            AppSwitcher.ReadPresence = h => mine.Contains(h) ? WindowPresence.Here : WindowPresence.Nowhere;
            var self = new UseApplicationAction(Environment.ProcessPath!, null, AppMode.Focus);
            Check("Use Application takes the dialog, not the disabled window behind it", AppSwitcher.FindWindow(self) == dialog);
            var why = await ActionRunner.PerformAsync(new ActionPlan.UseApp(self));
            await Task.Delay(200);
            var front = UI.Win32.GetForegroundWindow() == dialog;
            // A runner doesn't hand over the foreground, which Use Application now reports (S-084).
            if (Environment.GetEnvironmentVariable("APP_CI") == "1" && (!front || why?.StartsWith("Couldn't focus") == true))
                AgentLog.Line("SKIP Use Application gives the dialog focus: not in front, as on a CI desktop");
            else
                Check("Use Application gives the dialog focus", why is null && front, $"{why}");
        }
        finally
        {
            AppSwitcher.ReadPresence = saved;
            EnableWindow(owner, true);
            foreach (var window in new[] { dialog, tool, popup, owner }) DestroyWindow(window);
        }
    }

    /// S-084: focus that never arrives is said and logged; focus up to half a second late isn't a failure.
    private static async Task CheckFocusArrivalAsync()
    {
        var window = Create("Unnamed Manager test window", 0, TestWindowStyle.Captioned);
        var savedPresence = AppSwitcher.ReadPresence;
        var savedFocus = AppSwitcher.ReadFocus;
        AppSwitcher.ReadPresence = h => h == window ? WindowPresence.Here : WindowPresence.Nowhere;
        try
        {
            var config = ConfigLoader.Load($$"""
                { "version": 1, "entries": [ { "keys": "Ctrl+Alt+K", "title": "Self", "action": "self" } ],
                  "actions": { "self": { "type": "application", "exe": {{System.Text.Json.JsonSerializer.Serialize(Environment.ProcessPath)}}, "mode": "focus" } } }
                """).Loaded!;
            AppSwitcher.ReadFocus = _ => false;
            var runner = new ActionRunner();
            await runner.RunAsync(config.Leaders[0], config);
            var said = runner.LastFailure?.Message ?? "";
            var log = File.Exists(AppLog.TodayFile) ? await File.ReadAllTextAsync(AppLog.TodayFile) : "";
            Check("Use Application says when a window couldn't take focus, and logs it",
                said.StartsWith("Couldn't focus ") && log.Contains(said), said);

            var began = Environment.TickCount64;
            AppSwitcher.ReadFocus = _ => Environment.TickCount64 - began >= 450;
            var late = new ActionRunner();
            await late.RunAsync(config.Leaders[0], config);
            Check("focus up to half a second late isn't a failure", late.LastFailure is null, late.LastFailure?.Message ?? "");
        }
        finally
        {
            AppSwitcher.ReadPresence = savedPresence;
            AppSwitcher.ReadFocus = savedFocus;
            DestroyWindow(window);
        }
    }

    /// S-093: an entry's own icon in the Guide and Home, loaded with the config.
    private static async Task CheckEntryIconsAsync()
    {
        var original = await File.ReadAllTextAsync(App.Config.Path);
        var glyph = new IconSource.Glyph("\uE80F");
        var known = Guide.GuideIconCache.Known(glyph);
        await File.WriteAllTextAsync(App.Config.Path, """
            { "version": 1, "entries": [
              { "keys": "Hyper+Space", "title": "Main" },
              { "keys": "Hyper+Space A", "title": "Glyph", "icon": "U+E80F", "action": "notepad" },
              { "keys": "Hyper+Space B", "title": "No such glyph", "icon": "U+0E01", "action": "notepad" },
              { "keys": "Hyper+Space C", "title": "Gone", "icon": "C:\\unnamed-manager-missing\\gone.ico", "action": "notepad" },
              { "keys": "Hyper+Space D", "title": "File", "icon": "C:\\Windows\\win.ini", "action": "noop" } ],
              "actions": { "notepad": { "type": "application", "exe": "notepad.exe" } } }
            """);
        App.Config.Reload();
        for (var i = 0; i < 100 && !Guide.GuideIconCache.Idle; i++) await Task.Delay(50);
        await Task.Delay(50);
        Check("an entry's icon loads with the config, before any Guide shows",
            !known && Guide.GuideIconCache.Found(glyph), $"known before {known}");

        var loaded = App.Config.Current!;
        App.Guide.Show(loaded.Leaders[0], ["Main"], loaded);
        await Task.Delay(200);
        var rows = App.Guide.View.Rows.ToDictionary(r => r.Title);
        Check("an entry's own glyph wins over its app's icon", rows["Glyph"].Glyph == "\uE80F" && rows["Glyph"].Icon is null);
        Check("a code point the font doesn't have, or a file that's gone, shows no icon and no error",
            rows["No such glyph"] is { Glyph: "", Icon: null } && rows["Gone"] is { Glyph: "", Icon: null } && App.Config.Errors.Count == 0);
        Check("a file's icon shows", rows["File"].Icon is not null);
        App.Guide.Hide();
        await File.WriteAllTextAsync(App.Config.Path, original);
        App.Config.Reload();
        await Task.Delay(200);
    }

    /// S-098: eight groups in a few columns, inside the Guide's width limit.
    private static async Task CheckBigHomeAsync()
    {
        string[] groups = ["Hyper", "Meh", "Ctrl+Alt", "Ctrl+Shift", "Alt+Shift", "Ctrl+Cmd", "Cmd+Shift", "Cmd+Alt"];
        var entries = groups.SelectMany(g => new[] { "F13", "F14" }.Select(k =>
            $$"""{ "keys": "{{g}}+{{k}}", "title": "A long title for {{g}} {{k}}, so the columns are as wide as they get", "action": "noop" }"""));
        var result = ConfigLoader.Load($$"""{ "version": 1, "entries": [ {{string.Join(",", entries)}} ] }""");
        if (result.Loaded is not { } config)
        {
            Check("the big Home's config loads", false, string.Join(" | ", result.Errors));
            return;
        }
        var home = new Core.Keyboard.Home(config.Leaders, config.Leaders[0].Path.Leader.Modifiers);
        App.Guide.ShowHome(home, ["Home"], config);
        await Task.Delay(500);
        var view = App.Guide.View;
        var columns = view.ShownColumns;
        Check("eight groups make a few columns, the current one first with a divider after it",
            columns.Count == 3 && columns[0].Divided && !columns[1].Divided
            && columns[0].Rows[0].Title == home.Groups[0].Title && columns[0].Rows.Count == 3,
            $"{columns.Count} columns");
        var width = view.ActualWidth;
        var limit = view.MaxWidth;
        Check("every row of it is inside the Guide's width limit", width > 0 && width <= limit + 1 && view.ColumnsFit, $"{width} of {limit}");
        App.Guide.Hide();
    }

    /// S-114, S-115, S-116 (spec v24): Tidy Windows, Undo Layout and Arrange Windows on
    /// steps, through ActionRunner on fake windows, as a binding runs them; and the Guide's
    /// note under Undo Layout.
    private static async Task CheckLayoutAsync()
    {
        var saved = ActionRunner.Windows;
        var fake = new FakeWindowSystem();
        var settings = new WindowSettings { Apps = [new("Calculator.exe", new AppRules(Arrange: false))] };
        ActionRunner.Windows = new WindowControl(fake, () => settings);
        static Task<string?> Run(ConfigAction action) => ActionRunner.PerformAsync(ActionRegistry.Standard.Family(action.Type)!.Plan(action, PlanContext.Current)!);
        try
        {
            fake.Add(1, new(30, 40, 1000, 900));
            fake.Add(2, new(900, 20, 990, 1000));
            fake.Add(3, new(500, 100, 400, 400)).App = "Calculator";
            fake.Click(2);
            var tidied = await Run(new TidyAction());
            var halves = (fake.Windows[1].Frame, fake.Windows[2].Frame);
            Check("Tidy Windows makes two rough halves meet at the step nearest the middle, 8 apart, and leaves out an app that isn't arranged",
                tidied is null && halves == (new PixelRect(8, 8, 948, 1016), new PixelRect(964, 8, 948, 1016))
                && fake.Windows[3].Frame == new PixelRect(500, 100, 400, 400) && fake.Front == 2, $"{tidied} {halves}");
            await Run(new TidyAction());
            Check("tidying again moves nothing", (fake.Windows[1].Frame, fake.Windows[2].Frame) == halves);

            var undone = await Run(new UndoLayoutAction());
            var back = (fake.Windows[1].Frame, fake.Windows[2].Frame);
            await Run(new UndoLayoutAction());
            Check("Undo Layout puts the windows back where they were, and pressed again tidies them",
                undone is null && back == (new PixelRect(30, 40, 1000, 900), new PixelRect(900, 20, 990, 1000))
                && (fake.Windows[1].Frame, fake.Windows[2].Frame) == halves, $"{undone} {back}");

            // S-116: with the smallest cell 4 steps across, a 16:9 screen has room for three columns.
            fake.Windows[1].Frame = new(0, 0, 600, 1000);
            fake.Windows[2].Frame = new(700, 0, 600, 1000);
            fake.Add(4, new(1300, 0, 600, 1000));
            settings = settings with { Gap = 0, MinCell = new(4, 6) };
            await Run(new ArrangeAction(3));
            var columns = new[] { 1, 2, 4 }.Select(i => fake.Windows[i].Frame.Width).ToList();
            Check("with the smallest cell 4 steps across, three windows are three columns", columns.All(w => w == 640), string.Join(",", columns));

            fake.Windows.Clear();
            fake.ZOrder.Clear();
            fake.Front = null;
            Check("Tidy Windows with no window says so", await Run(new TidyAction()) == "No window to tidy.");
        }
        finally
        {
            ActionRunner.Windows = saved;
        }

        var config = ConfigLoader.Load("""
            { "version": 1, "entries": [ { "keys": "Ctrl+Alt+W", "title": "Windows" }, { "keys": "Ctrl+Alt+W U", "title": "Undo layout", "action": "window-undo" },
              { "keys": "Ctrl+Alt+W T", "title": "Tidy", "action": "window-tidy" } ] }
            """).Loaded!;
        App.Guide.Show(config.Leaders[0], ["Windows"], config);
        await Task.Delay(150);
        var notes = App.Guide.View.Rows.Select(r => $"{r.Title}:{r.Note}").ToList();
        Check("the Guide says press again to redo under Undo Layout, and under no other binding",
            notes.SequenceEqual(["Undo layout:press again to redo", "Tidy:"]), string.Join(" / ", notes));
        App.Guide.Hide();
    }

    /// S-117 (spec v25): Pin Window through ActionRunner on fake windows, as a binding runs
    /// it: what a pin stops, the toggle, and the edge strip in Tidy Windows and Undo Layout.
    private static async Task CheckPinsAsync()
    {
        var saved = ActionRunner.Windows;
        var fake = new FakeWindowSystem { DesktopCount = 2 };
        var settings = new WindowSettings { Gap = 0 };
        var control = new WindowControl(fake, () => settings);
        ActionRunner.Windows = control;
        static Task<string?> Run(ConfigAction action) => ActionRunner.PerformAsync(ActionRegistry.Standard.Family(action.Type)!.Plan(action, PlanContext.Current)!);
        try
        {
            fake.Add(2, new(1000, 20, 900, 1000));
            fake.Add(3, new(400, 40, 700, 900));
            fake.Add(1, new(0, 0, 300, 1032));
            var pinned = await Run(BuiltInActions.Action("window-pin-position")!);
            var placed = await Run(new PlaceAction("rightHalf", null));
            Check("a window pinned in place doesn't move for Place Window, and says so",
                pinned is null && placed == WindowControl.PinnedInPlaceMessage && fake.Windows[1].Frame == new PixelRect(0, 0, 300, 1032), $"{pinned} {placed}");
            var tidied = await Run(new TidyAction());
            Check("Tidy Windows leaves the pinned window where it is and lays out the others beside its strip, which ends on a step",
                tidied is null && fake.Windows[1].Frame == new PixelRect(0, 0, 300, 1032)
                && fake.Windows[3].Frame == new PixelRect(320, 0, 800, 1032) && fake.Windows[2].Frame == new PixelRect(1120, 0, 800, 1032),
                $"{tidied} {fake.Windows[3].Frame} {fake.Windows[2].Frame}");
            fake.Click(3);
            Check("Swap Window doesn't trade places with a pinned window", await Run(new SwapAction("left")) == WindowControl.PinnedInPlaceMessage);
            fake.Click(1);
            await Run(new PinAction("position"));
            var sentPinned = await Run(BuiltInActions.Action("window-pin-space")!);
            var sent = await Run(new SpaceSendAction(SpaceTarget.Of("right")));
            Check("Pin Window with position takes off the place only, and a window pinned to its desktop isn't sent",
                sentPinned is null && control.PinPartsOf(new WindowRef(1)) == PinParts.Space && sent == WindowControl.PinnedToDesktopMessage
                && fake.Windows[1].Desktop == 0, $"{control.PinPartsOf(new WindowRef(1))} {sent}");
            await Run(new PinAction("space"));
            fake.Click(2);
            await Run(new UndoLayoutAction());
            Check("with no pins, Undo Layout puts back the windows Tidy Windows moved", fake.Windows[2].Frame == new PixelRect(1000, 20, 900, 1000), $"{fake.Windows[2].Frame}");
        }
        finally
        {
            ActionRunner.Windows = saved;
        }
    }

    /// S-118, S-119 (spec v25, v26): a ring around a window of the test's own, directly below
    /// it or above it, and the dimming below the ring, through the real overlay.
    private static async Task CheckBordersAsync()
    {
        var window = Create("Unnamed Manager test window", 0, TestWindowStyle.Captioned);
        var settings = new WindowSettings { Border = new BorderSettings(Width: 4, Focused: "#FF000080"), Dim = 0.1 };
        using var overlay = new BorderOverlay(() => settings, () => [], () => window);
        try
        {
            await Task.Delay(500);
            var now = overlay.Now;
            var ring = now.FocusRing;
            UI.Win32.GetWindowRect(ring, out var r);
            var scale = UI.Win32.GetDpiForWindow(window) / 96.0;
            var width = (int)Math.Round(4 * scale, MidpointRounding.AwayFromZero);
            var frame = now.FocusFrame ?? default;
            Check("a ring shows around the focused window, sticking out the width past its edges, in the color from the file",
                now.FocusShows && r.Left == frame.X - width && r.Right == frame.Right + width && r.Top == frame.Y - width && now.FocusColor == 0x80FF0000,
                $"{now} ring {r.Left},{r.Top},{r.Right},{r.Bottom}");
            Check("the ring is directly below its window, and the dimming directly below the ring, one layer for each display",
                GetWindow(window, GW_HWNDNEXT) == ring && now.Dimmers == Screens().Count && ClassName(GetWindow(ring, GW_HWNDNEXT)) == "UnnamedManagerDim",
                $"{ClassName(GetWindow(window, GW_HWNDNEXT))} {now.Dimmers}");
            settings = settings with { Border = settings.Border with { Place = BorderSettings.Above } };
            await Task.Delay(300);
            Check("with place above, the ring is directly above its window", GetWindow(window, GW_HWNDPREV) == ring,
                ClassName(GetWindow(window, GW_HWNDPREV)));
            settings = settings with { Border = new BorderSettings(), Dim = 0 };
            await Task.Delay(300);
            Check("nothing shows while borders and dimming are both off",
                !UI.Win32.IsWindowVisible(ring) && overlay.Now is { FocusShows: false, Dimmers: 0 }, $"{overlay.Now}");
        }
        finally
        {
            DestroyWindow(window);
        }
    }

    private static IReadOnlyList<Screen> Screens() => new Win32WindowSystem().Screens();

    private static string ClassName(nint hwnd)
    {
        var buffer = new char[64];
        return new string(buffer, 0, GetClassNameW(hwnd, buffer, 64));
    }

    private const uint GW_HWNDNEXT = 2, GW_HWNDPREV = 3;
    [LibraryImport("user32.dll")] private static partial nint GetWindow(nint hwnd, uint cmd);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int GetClassNameW(nint hwnd, [Out] char[] name, int max);

    /// S-100, S-101: an empty list's row, and More's.
    private static async Task CheckListRowsAsync()
    {
        var config = ConfigLoader.Load("""
            { "version": 1, "entries": [ { "keys": "Alt+Tab", "title": "Recent", "list": { "type": "windows.recent", "count": 20 } } ] }
            """).Loaded!;
        var empty = config.Leaders[0].Filled([], null);
        App.Guide.Show(empty, [.. empty.PathTitles], config);
        await Task.Delay(150);
        var rows = App.Guide.View.Rows;
        Check("an empty list says No recent windows, not as a group header",
            rows.Count == 1 && rows[0].Title == "No recent windows" && rows[0].Kind == Guide.GuideRow.RowKind.Empty);
        var paged = config.Leaders[0].Filled([.. Enumerable.Range(1, 20).Select(i => new ListItem(i, $"Window {i}"))], null);
        App.Guide.Show(paged, [.. paged.PathTitles], config);
        await Task.Delay(150);
        // Its words alone don't show this: with no peer, Announce says nothing and throws nothing (S-099).
        Check("the Guide has a peer to announce through", App.Guide.View.CanAnnounce);
        var more = App.Guide.View.Rows.Last();
        Check("More has a menu's chevron and is read as a menu", more.Title == "More" && more.Spoken == "0, More, menu", more.Spoken);
        App.Guide.Hide();
    }

    /// S-102: the fade, by the clock, with lengths of the test's own.
    private static async Task CheckFadeAsync()
    {
        var config = ConfigLoader.Load("""
            { "version": 1, "entries": [
              { "keys": "F24", "title": "One" }, { "keys": "F24 A", "title": "A", "action": "noop" },
              { "keys": "F24 M", "title": "Two" }, { "keys": "F24 M B", "title": "B", "action": "noop" } ] }
            """).Loaded!;
        var menu = config.Leaders[0];
        var inner = menu.Children[1];
        var guide = App.Guide;
        var saved = guide.FadeTime;
        guide.Hide();
        for (var i = 0; i < 80 && guide.OnScreen; i++) await Task.Delay(25);
        var front = UI.Win32.GetForegroundWindow();
        try
        {
            guide.FadeTime = () => TimeSpan.Zero;
            guide.Show(menu, ["One"], config);
            var atOnce = guide is { IsShown: true, Opacity: 255 };
            guide.Hide();
            Check("with animation effects off, showing and hiding take no time", atOnce && !guide.OnScreen);

            guide.FadeTime = () => TimeSpan.FromMilliseconds(400);
            guide.Show(menu, ["One"], config);
            await Task.Delay(120);
            var part = guide.Opacity;
            await Task.Delay(500);
            Check("showing fades in", part < 255 && guide.Opacity == 255, $"{part}, then {guide.Opacity}");

            guide.Show(inner, ["One", "Two"], config);
            Check("a menu change is instant", guide is { IsShown: true, Opacity: 255 });

            var began = Environment.TickCount64;
            guide.Hide();
            var asked = Environment.TickCount64 - began;
            var going = !guide.IsShown && guide.OnScreen;
            Check("hiding doesn't keep its caller waiting", going && asked < 100, $"{asked} ms");
            await Task.Delay(700);
            Check("the hide finishes by the clock", !guide.OnScreen);

            guide.Show(menu, ["One"], config);
            await Task.Delay(500);
            guide.Hide();
            await Task.Delay(100);
            guide.Show(menu, ["One"], config);
            await Task.Delay(700);
            Check("a Guide shown again during a fade out stays up", guide is { IsShown: true, OnScreen: true, Opacity: 255 }, $"{guide.Opacity}");
            Check("the fade never changes the foreground window", UI.Win32.GetForegroundWindow() == front);
        }
        finally
        {
            guide.FadeTime = () => TimeSpan.Zero;
            guide.Hide();
            guide.FadeTime = saved;
        }
    }

    private enum TestWindowStyle { Captioned, Popup, Tool }

    private static nint Create(string title, nint owner, TestWindowStyle style)
    {
        const uint popup = 0x80000000, visible = 0x10000000, caption = 0x00C00000, system = 0x00080000;
        var bits = popup | visible | (style == TestWindowStyle.Popup ? 0 : caption | system);
        var extended = style == TestWindowStyle.Tool ? 0x80u : 0;
        return CreateWindowExW(extended, "STATIC", title, bits, 200, 200, 360, 220, owner, 0, 0, 0);
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial nint CreateWindowExW(uint extended, string className, string title, uint style, int x, int y, int width, int height, nint owner, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnableWindow(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool enable);
}
