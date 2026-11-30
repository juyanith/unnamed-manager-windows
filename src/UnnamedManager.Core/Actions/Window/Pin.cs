using System.Text.Json.Nodes;
using UnnamedManager.Core.Windows;

namespace UnnamedManager.Core.Config;

/// The parts of a pin a window has (spec v25): its desktop (the spec's Space), its place, or both.
[Flags]
public enum PinParts
{
    None = 0,
    Space = 1,
    Position = 2,
    Both = Space | Position,
}

public static class PinScope
{
    public const string Space = "space", Position = "position", Both = "both";
    public static readonly string[] Values = [Space, Position, Both];

    /// The parts `pin` names.
    public static PinParts Parts(string pin) => pin switch
    {
        Space => PinParts.Space,
        Position => PinParts.Position,
        _ => PinParts.Both,
    };

    /// Pin Window's toggle: a window with every part `pin` names loses them; otherwise it gains them.
    public static PinParts Toggled(PinParts parts, string pin)
    {
        var named = Parts(pin);
        return (parts & named) == named ? parts & ~named : parts | named;
    }

    /// What the Actions page and Help call each value.
    public static string Label(string pin) => pin switch
    {
        Space => "Its desktop",
        Position => "Its place",
        _ => "Its desktop and place",
    };
}

/// Pin Window (spec v25): pins the focused window to its desktop, its place, or both, so
/// this app's actions don't move it, or unpins it.
public sealed record PinAction(string Pin = PinScope.Both) : ConfigAction
{
    public override string Type => "window.pin";
    public override string DisplayName => "Pin Window";
}

public sealed class PinFamily : IActionFamily
{
    public IReadOnlyList<ActionKind> Kinds { get; } = [new("window.pin", "Pin Window")];

    public ConfigAction Read(ActionFields f)
    {
        f.Allow("pin");
        return new PinAction(f.Choice("pin", PinScope.Values, Rule.BadWindowValue) ?? PinScope.Both);
    }

    /// `pin` is left out for the default, both.
    public IReadOnlyList<KeyValuePair<string, JsonNode>> Write(ConfigAction action) =>
        ((PinAction)action).Pin == PinScope.Both ? [] : [new("pin", ((PinAction)action).Pin)];

    public IReadOnlyList<JsonObject> Schema(string type) =>
    [
        ActionSchema.Variant(type, new JsonObject
        {
            ["pin"] = new JsonObject
            {
                ["description"] = "What to pin: the window's Space or desktop, its place, or both (default). Run again on a window with every part pinned, it unpins them.",
                ["enum"] = new JsonArray([.. PinScope.Values.Select(v => (JsonNode)v)]),
            },
        }),
    ];

    /// `window-pin`, and `window-pin-space`, `window-pin-position` and `window-pin-both` (spec v25).
    public ConfigAction? BuiltIn(string type, string? value) =>
        value is null ? new PinAction() : PinScope.Values.Contains(value) ? new PinAction(value) : null;

    /// `window-pin-both` is `window-pin` again, so only `window-pin` is listed, as with Arrange Windows.
    public IReadOnlyList<string?> BuiltInValues(string type) => [null, PinScope.Space, PinScope.Position];

    public ActionPlan Plan(ConfigAction action, PlanContext context) =>
        new ActionPlan.Window(new WindowCommand.Pin(((PinAction)action).Pin));
}
