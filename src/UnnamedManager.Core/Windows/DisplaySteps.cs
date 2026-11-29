using System.Globalization;
using System.Text.RegularExpressions;
using UnnamedManager.Core.Config;

namespace UnnamedManager.Core.Windows;

/// A display's key in `windows.displays` (spec v24): its size in effective pixels, the
/// size Windows scales to, as width, a lowercase x and height, such as "3840x1080".
public static partial class DisplayKey
{
    [GeneratedRegex(@"^([0-9]+)x([0-9]+)$")]
    private static partial Regex Pattern();

    /// A width, an `x` and a height, each a whole number from 1.
    public static bool IsValid(string key) =>
        Pattern().Match(key) is { Success: true } m
        && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var w) && w >= 1
        && int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var h) && h >= 1;

    /// The size in effective pixels: the monitor's pixels at its scale, rounded.
    public static (int Width, int Height) Size(Screen screen)
    {
        var scale = screen.Scale > 0 ? screen.Scale : 1;
        return ((int)Math.Round(screen.Bounds.Width / scale, MidpointRounding.AwayFromZero),
            (int)Math.Round(screen.Bounds.Height / scale, MidpointRounding.AwayFromZero));
    }

    public static string For(Screen screen)
    {
        var (w, h) = Size(screen);
        return string.Create(CultureInfo.InvariantCulture, $"{w}x{h}");
    }
}

/// Steps (spec v24): the equal parts that cut a display's usable area, and the smallest
/// cell Arrange Windows makes there.
public static class DisplaySteps
{
    /// The guess from the display's shape: the short side gets 12, the long side 12 for
    /// each whole time the short side fits into it. The shape is the whole frame, not
    /// the usable area.
    public static StepCount Guess(int width, int height)
    {
        int longSide = Math.Max(width, height), shortSide = Math.Max(1, Math.Min(width, height));
        var longSteps = 12 * Math.Max(1, longSide / shortSide);
        return width >= height ? new StepCount(longSteps, 12) : new StepCount(12, longSteps);
    }

    /// The display's steps: its own in `windows.displays`, or the guess.
    public static StepCount Steps(WindowSettings settings, Screen screen) =>
        (settings.Display(DisplayKey.For(screen))?.Steps ?? Guess(screen.Bounds.Width, screen.Bounds.Height)).Clamped;

    /// The display's smallest cell: its own, or the shared one.
    public static StepCount MinCell(WindowSettings settings, Screen screen) =>
        (settings.Display(DisplayKey.For(screen))?.MinCell ?? settings.MinCell).Clamped;

    /// An app's smallest window size in this screen's pixels, from `windows.apps` (spec v24).
    public static (int Width, int Height) Minimum(WindowSettings settings, FrontApp? app, Screen screen)
    {
        if (app is null) return (0, 0);
        foreach (var (id, rules) in settings.Apps)
            if (app.Is(id) && (rules.MinWidth > 0 || rules.MinHeight > 0))
                return (screen.Pixels(Math.Max(0, rules.MinWidth)), screen.Pixels(Math.Max(0, rules.MinHeight)));
        return (0, 0);
    }
}
