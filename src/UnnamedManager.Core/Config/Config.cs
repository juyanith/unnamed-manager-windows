namespace UnnamedManager.Core.Config;

/// The config file, config.json (spec/CONFIG-SPEC.md). Reading is strict: an
/// unknown field is an error, so a typo never silently does nothing. Rules that
/// need the whole file live in ConfigValidator.
public sealed record Config
{
    public const int SupportedVersion = 1;

    /// The `$schema` line for editors, kept as written.
    public string? Schema { get; init; }
    public int Version { get; init; } = SupportedVersion;
    public RuntimeSettings Runtime { get; init; } = new();
    public UISettings UI { get; init; } = new();
    /// Settings the window actions share (spec v3).
    public WindowSettings Windows { get; init; } = new();
    /// In file order.
    public IReadOnlyList<Entry> Entries { get; init; } = [];
    /// Action id to action, in file order. JSON objects have no order, but
    /// keeping the file's keeps the Actions page and the writer predictable.
    public IReadOnlyList<KeyValuePair<string, ConfigAction>> Actions { get; init; } = [];
    public IReadOnlyList<ConfigContext> Contexts { get; init; } = [];

    public ConfigAction? Action(string id) => Actions.FirstOrDefault(a => a.Key == id).Value;
}

public sealed record RuntimeSettings
{
    public string CancelKey { get; init; } = "Escape";
    /// "" turns Back off.
    public string BackKey { get; init; } = "Backspace";
    public bool ShowHud { get; init; } = true;
    public int HudDelayMs { get; init; }
    public int TimeoutMs { get; init; }
}

public sealed record UISettings
{
    public string Theme { get; init; } = "system";
    public string Position { get; init; } = "center";
    public bool ErrorFlash { get; init; } = true;
    public bool ErrorBell { get; init; } = true;
}

public sealed record WindowSettings
{
    /// The range of `maxColumns` and `maxRows`, retired in spec v24 but still checked.
    public const int MinLimit = 1, MaxLimit = 8;

    /// The smallest cell Arrange Windows makes, in steps, when the file has none (spec v24).
    public static readonly StepCount StandardMinCell = new(6, 6);

    /// Effective pixels Place Window, Fill and Arrange Windows leave around windows and between them.
    public double Gap { get; init; } = 8;
    /// The smallest cell Arrange Windows makes, in steps (spec v24). It sets the most columns and rows.
    public StepCount MinCell { get; init; } = StandardMinCell;
    /// Settings for each display, keyed by its size in effective pixels, such as "3840x1080", in file order (spec v24).
    public IReadOnlyList<KeyValuePair<string, DisplaySettings>> Displays { get; init; } = [];
    /// Spec v8 to v23. From spec v24 they load with the `retired-setting` warning, do nothing, and are never written.
    public int? MaxColumns { get; init; }
    public int? MaxRows { get; init; }
    /// Focus Window's and Swap Window's distances, in effective pixels (spec v12).
    public double MinVisible { get; init; } = 20;
    public double RowTolerance { get; init; } = 20;
    public double TieTolerance { get; init; } = 2;
    /// Rules for each app's windows, keyed by app id, in file order (spec v15).
    public IReadOnlyList<KeyValuePair<string, AppRules>> Apps { get; init; } = [];
    /// Rings around the focused window and pinned ones (spec v25, v26). Off unless `Width` is above 0.
    public BorderSettings Border { get; init; } = new();
    /// How dark the layer behind the focused window is, from 0, off, to 1 (spec v25).
    public double Dim { get; init; }

    /// Whether an app's windows get a border: false for one with `"border": false` (spec v25).
    public bool ShowsBorder(FrontApp? app) => app is null || !Apps.Any(a => !a.Value.Border && app.Is(a.Key));

    /// The app ids an action leaves out: those whose `rule` is false.
    public IReadOnlyList<string> LeftOut(Func<AppRules, bool> rule) => [.. Apps.Where(a => !rule(a.Value)).Select(a => a.Key)];

    /// The entry in `displays` for a display of this size, as `DisplayKey` writes it.
    public DisplaySettings? Display(string key) => Displays.FirstOrDefault(d => d.Key == key).Value;

    public bool Equals(WindowSettings? other) => other is not null
        && (Gap, MinCell, MaxColumns, MaxRows, MinVisible, RowTolerance, TieTolerance) == (other.Gap, other.MinCell, other.MaxColumns, other.MaxRows, other.MinVisible, other.RowTolerance, other.TieTolerance)
        && Border == other.Border && Dim == other.Dim
        && Displays.SequenceEqual(other.Displays) && Apps.SequenceEqual(other.Apps);

    public override int GetHashCode() => HashCode.Combine(Gap, MinCell, MinVisible, RowTolerance, TieTolerance, Displays.Count, Apps.Count);
}

/// A count of steps across and down (spec v24): how many equal parts cut a display's
/// usable area, or the smallest cell Arrange Windows makes. Values stay as written, so
/// the validator can name one out of range.
public readonly record struct StepCount(int Across, int Down)
{
    public const int Min = 1, Max = 96;

    /// Both counts in range, for a value the validator hasn't checked.
    public StepCount Clamped => new(Math.Clamp(Across, Min, Max), Math.Clamp(Down, Min, Max));

    public override string ToString() => $"{Across} × {Down}";
}

/// `windows.border` (spec v25, v26): rings around the focused window and pinned ones.
/// `Focused` null follows Windows' accent color; colors stay as written, so the
/// validator can name a bad one.
public sealed record BorderSettings(double Width = 0, double Radius = 16, string? Focused = null, string? Pinned = null, string Place = BorderSettings.Below)
{
    public const string Below = "below", Above = "above", StandardPinned = "#FF9500";
    public static readonly string[] Places = [Below, Above];

    public bool IsOn => Width > 0;
    public bool IsAbove => Place == Above;

    /// Red, green, blue and opacity of `#RRGGBB` or `#RRGGBBAA`, or null for anything else.
    public static (byte R, byte G, byte B, byte A)? Components(string? hex)
    {
        if (hex is not { Length: 7 or 9 } || hex[0] != '#') return null;
        var bytes = new byte[4] { 0, 0, 0, 255 };
        for (var i = 0; i < (hex.Length - 1) / 2; i++)
            if (!byte.TryParse(hex.AsSpan(1 + 2 * i, 2), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out bytes[i]))
                return null;
        return (bytes[0], bytes[1], bytes[2], bytes[3]);
    }

    /// A color as the file writes it: `#RRGGBB`, with `AA` only when it isn't solid.
    public static string Hex(byte r, byte g, byte b, byte a = 255) =>
        a == 255 ? $"#{r:X2}{g:X2}{b:X2}" : $"#{r:X2}{g:X2}{b:X2}{a:X2}";
}

/// One display's settings in `windows.displays` (spec v24); null uses the guess, or the shared `minCell`.
public sealed record DisplaySettings(StepCount? Steps = null, StepCount? MinCell = null);

/// Which window actions take an app's windows (spec v15). False leaves them out.
/// `MinWidth` and `MinHeight` are the smallest size, in effective pixels, that Arrange
/// Windows and Tidy Windows give its windows (spec v24); 0 sets none. `Border` false: its
/// windows never get a border (spec v25).
public sealed record AppRules(bool Focus = true, bool Swap = true, bool Arrange = true, double MinWidth = 0, double MinHeight = 0, bool Border = true);

/// What a list holds (spec v18, Lists). Values stay as written, so the validator can
/// name a wrong one. `Minimized` and `Spaces` are null when the file leaves them out,
/// since with `"choose": "swap"` writing one at all is an error (spec v19).
public sealed record ListSpec(string Type = ListSpec.RecentWindows, int Count = 9, bool? Minimized = null, string? Spaces = null,
    string Scope = "all", string Choose = "focus")
{
    public const string RecentWindows = "windows.recent";
    public const int MinCount = 1, MaxCount = 99;
    public static readonly string[] SpacesValues = ["all", "current"];
    public static readonly string[] ScopeValues = ["all", "display"];
    public static readonly string[] ChooseValues = ["focus", "swap"];

    /// Choosing an item swaps with its window, instead of focusing it.
    public bool Swaps => Choose == "swap";
    /// Swap only works with windows shown on the current desktop.
    public bool IncludesMinimized => !Swaps && (Minimized ?? true);
    public bool CurrentDesktopOnly => Swaps || Spaces == "current";
    public bool DisplayOnly => Scope == "display";
}

/// A menu (no action) or a binding (with an action). `Hold` makes a leader's menus held
/// menus, and `List` makes a menu a list the app fills (spec v18).
public sealed record Entry(string Keys, string Title, string? Action = null, string? Icon = null, bool Hold = false, ListSpec? List = null)
{
    public bool IsMenu => Action is null;
}

/// A named set of apps for Context Aware actions. On Windows, a name ending in
/// `.exe` is an exe and any other is an AppUserModelID (spec v4).
public sealed record ConfigContext(string Id, IReadOnlyList<string> Apps);

/// Any action. Each family (ActionFamilies.cs) has its own subclasses; Context
/// Aware combines other actions and isn't a family.
public abstract record ConfigAction
{
    /// The `type` value in the file.
    public abstract string Type { get; }
    /// The glossary name shown in the UI.
    public abstract string DisplayName { get; }
}

/// Context Aware: the variant for the first matching context, else the fallback.
public sealed record ContextualAction(IReadOnlyList<KeyValuePair<string, ConfigAction>> Variants, ConfigAction? Fallback) : ConfigAction
{
    public override string Type => "contextual";
    public override string DisplayName => "Context Aware";
}
