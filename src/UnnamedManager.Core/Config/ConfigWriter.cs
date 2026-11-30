using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace UnnamedManager.Core.Config;

/// Writes a config as JSON with a fixed layout (S-048), the same as the Mac app's:
/// the same key order every time, one line per entry, action and context, and
/// defaults left out, so an edit changes only the lines it touches.
public static class ConfigWriter
{
    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Write(Config config, ActionRegistry? registry = null)
    {
        registry ??= ActionRegistry.Standard;
        var sections = new List<string>();
        if (config.Schema is { } schema) sections.Add($"  \"$schema\": {Quote(schema)}");
        sections.Add($"  \"version\": {config.Version}");
        if (Runtime(config.Runtime) is { } runtime) sections.Add($"  \"runtime\": {runtime}");
        if (UI(config.UI) is { } ui) sections.Add($"  \"ui\": {ui}");
        if (Windows(config.Windows) is { } windows) sections.Add($"  \"windows\": {windows}");
        sections.Add(List("entries", config.Entries.Select(Entry)));
        if (config.Actions.Count > 0)
        {
            var lines = config.Actions.Select(a => $"    {Quote(a.Key)}: {Action(a.Value, config.Contexts, registry)}");
            sections.Add("  \"actions\": {\n" + string.Join(",\n", lines) + "\n  }");
        }
        if (config.Contexts.Count > 0) sections.Add(List("contexts", config.Contexts.Select(Context)));
        return "{\n" + string.Join(",\n", sections) + "\n}\n";
    }

    /// One action as an inline object, `type` first.
    public static string Action(ConfigAction action, IReadOnlyList<ConfigContext> contexts, ActionRegistry? registry = null)
    {
        registry ??= ActionRegistry.Standard;
        var fields = new List<(string, string)> { ("type", Quote(action.Type)) };
        if (action is ContextualAction contextual)
        {
            // Variants follow the contexts' order, which decides which one wins.
            var order = contexts.Select(c => c.Id).ToList();
            var variants = contextual.Variants.OrderBy(v => order.IndexOf(v.Key) is var i and >= 0 ? i : int.MaxValue).ThenBy(v => v.Key, StringComparer.Ordinal);
            fields.Add(("variants", Object(variants.Select(v => (v.Key, Action(v.Value, contexts, registry))).ToList())));
            if (contextual.Fallback is { } fallback) fields.Add(("fallback", Action(fallback, contexts, registry)));
        }
        else
        {
            var family = registry.Family(action.Type) ?? throw new InvalidOperationException($"No family writes “{action.Type}”.");
            fields.AddRange(family.Write(action).Select(f => (f.Key, Node(f.Value))));
        }
        return Object(fields);
    }

    private static string List(string name, IEnumerable<string> lines)
    {
        var all = lines.ToList();
        return all.Count == 0 ? $"  {Quote(name)}: []" : $"  {Quote(name)}: [\n" + string.Join(",\n", all.Select(l => "    " + l)) + "\n  ]";
    }

    private static string Object(IReadOnlyList<(string Key, string Value)> fields) =>
        fields.Count == 0 ? "{}" : "{ " + string.Join(", ", fields.Select(f => $"{Quote(f.Key)}: {f.Value}")) + " }";

    private static string Entry(Entry entry)
    {
        var fields = new List<(string, string)> { ("keys", Quote(entry.Keys)), ("title", Quote(entry.Title)) };
        if (entry.Action is { } action) fields.Add(("action", Quote(action)));
        if (entry.Icon is { } icon) fields.Add(("icon", Quote(icon)));
        if (entry.Hold) fields.Add(("hold", "true"));
        if (entry.List is { } list) fields.Add(("list", List(list)));
        return Object(fields);
    }

    /// A list with its defaults left out (spec v18). A field the file wrote stays written.
    private static string List(ListSpec list)
    {
        var d = new ListSpec();
        var fields = new List<(string, string)> { ("type", Quote(list.Type)) };
        if (list.Count != d.Count) fields.Add(("count", list.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (list.Minimized is { } minimized) fields.Add(("minimized", minimized ? "true" : "false"));
        if (list.Spaces is { } spaces) fields.Add(("spaces", Quote(spaces)));
        if (list.Scope != d.Scope) fields.Add(("scope", Quote(list.Scope)));
        if (list.Choose != d.Choose) fields.Add(("choose", Quote(list.Choose)));
        return Object(fields);
    }

    private static string Context(ConfigContext context) =>
        Object([("id", Quote(context.Id)), ("apps", "[" + string.Join(", ", context.Apps.Select(Quote)) + "]")]);

    private static string? Runtime(RuntimeSettings runtime)
    {
        var d = new RuntimeSettings();
        var fields = new List<(string, string)>();
        if (runtime.CancelKey != d.CancelKey) fields.Add(("cancelKey", Quote(runtime.CancelKey)));
        if (runtime.BackKey != d.BackKey) fields.Add(("backKey", Quote(runtime.BackKey)));
        if (runtime.ShowHud != d.ShowHud) fields.Add(("showHud", Bool(runtime.ShowHud)));
        if (runtime.HudDelayMs != d.HudDelayMs) fields.Add(("hudDelayMs", runtime.HudDelayMs.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (runtime.TimeoutMs != d.TimeoutMs) fields.Add(("timeoutMs", runtime.TimeoutMs.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return fields.Count == 0 ? null : Object(fields);
    }

    private static string? UI(UISettings ui)
    {
        var d = new UISettings();
        var fields = new List<(string, string)>();
        if (ui.Theme != d.Theme) fields.Add(("theme", Quote(ui.Theme)));
        if (ui.Position != d.Position) fields.Add(("position", Quote(ui.Position)));
        if (ui.ErrorFlash != d.ErrorFlash) fields.Add(("errorFlash", Bool(ui.ErrorFlash)));
        if (ui.ErrorBell != d.ErrorBell) fields.Add(("errorBell", Bool(ui.ErrorBell)));
        return fields.Count == 0 ? null : Object(fields);
    }

    /// Settings left out at their defaults. Every app in `apps` is written with all
    /// three rules, so an app with every rule true stays listed (spec v15).
    private static string? Windows(WindowSettings windows)
    {
        var d = new WindowSettings();
        var fields = new List<(string, string)>();
        if (windows.Gap != d.Gap) fields.Add(("gap", Number(windows.Gap)));
        // maxColumns and maxRows are retired (spec v24): saving drops them.
        if (windows.MinCell != d.MinCell) fields.Add(("minCell", Steps(windows.MinCell)));
        var displays = windows.Displays.Select(p => (p.Key, Value: Display(p.Value))).Where(p => p.Value is not null).Select(p => (p.Key, p.Value!)).ToList();
        if (displays.Count > 0) fields.Add(("displays", Object(displays)));
        if (windows.MinVisible != d.MinVisible) fields.Add(("minVisible", Number(windows.MinVisible)));
        if (windows.RowTolerance != d.RowTolerance) fields.Add(("rowTolerance", Number(windows.RowTolerance)));
        if (windows.TieTolerance != d.TieTolerance) fields.Add(("tieTolerance", Number(windows.TieTolerance)));
        if (windows.Apps.Count > 0)
            fields.Add(("apps", Object([.. windows.Apps.Select(a => (a.Key, AppRules(a.Value)))])));
        if (Border(windows.Border) is { } border) fields.Add(("border", border));
        if (windows.Dim != d.Dim) fields.Add(("dim", Number(windows.Dim)));
        return fields.Count == 0 ? null : Object(fields);
    }

    /// `windows.border`, each field left out at its default, and the whole object when all are (spec v25, v26).
    private static string? Border(BorderSettings border)
    {
        var d = new BorderSettings();
        var fields = new List<(string, string)>();
        if (border.Width != d.Width) fields.Add(("width", Number(border.Width)));
        if (border.Radius != d.Radius) fields.Add(("radius", Number(border.Radius)));
        if (border.Focused is { } focused) fields.Add(("focused", Quote(focused)));
        if (border.Pinned is { } pinned) fields.Add(("pinned", Quote(pinned)));
        if (border.Place != d.Place) fields.Add(("place", Quote(border.Place)));
        return fields.Count == 0 ? null : Object(fields);
    }

    /// Every rule Windows has, and the smallest size only when it isn't 0 (spec v24).
    private static string AppRules(AppRules rules)
    {
        var fields = new List<(string, string)> { ("focus", Bool(rules.Focus)), ("swap", Bool(rules.Swap)), ("arrange", Bool(rules.Arrange)) };
        if (rules.MinWidth != 0) fields.Add(("minWidth", Number(rules.MinWidth)));
        if (rules.MinHeight != 0) fields.Add(("minHeight", Number(rules.MinHeight)));
        // `border` only when it's false (spec v25).
        if (!rules.Border) fields.Add(("border", "false"));
        return Object(fields);
    }

    /// A display with neither setting is left out (spec v24).
    private static string? Display(DisplaySettings display)
    {
        var fields = new List<(string, string)>();
        if (display.Steps is { } steps) fields.Add(("steps", Steps(steps)));
        if (display.MinCell is { } cell) fields.Add(("minCell", Steps(cell)));
        return fields.Count == 0 ? null : Object(fields);
    }

    private static string Steps(StepCount steps) => Object([("across", Number(steps.Across)), ("down", Number(steps.Down))]);

    private static string Bool(bool value) => value ? "true" : "false";

    private static string Number(double value) => JsonValue.Create(value).ToJsonString();

    /// A family's field value, inline: objects and lists on one line.
    private static string Node(JsonNode? node) => node switch
    {
        JsonObject o => Object(o.Select(p => (p.Key, Node(p.Value))).ToList()),
        JsonArray a => "[" + string.Join(", ", a.Select(Node)) + "]",
        null => "null",
        _ => node.ToJsonString(Relaxed),
    };

    /// A JSON string literal; slashes and non-ASCII text stay as written.
    public static string Quote(string text)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            writer.WriteStringValue(text);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
