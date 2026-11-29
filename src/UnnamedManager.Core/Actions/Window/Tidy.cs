using System.Text.Json.Nodes;
using UnnamedManager.Core.Windows;

namespace UnnamedManager.Core.Config;

/// Tidy Windows (spec v24): snaps the windows on the focused window's display into the
/// columns and rows their places suggest. It has no fields.
public sealed record TidyAction : ConfigAction
{
    public override string Type => "window.tidy";
    public override string DisplayName => "Tidy Windows";
}

/// Undo Layout (spec v24): puts back what the last Tidy Windows or Arrange Windows moved
/// on the focused window's display, and puts the layout back when pressed again.
public sealed record UndoLayoutAction : ConfigAction
{
    public override string Type => "window.undo";
    public override string DisplayName => "Undo Layout";
}

public sealed class TidyFamily : IActionFamily
{
    public IReadOnlyList<ActionKind> Kinds { get; } = [new("window.tidy", "Tidy Windows"), new("window.undo", "Undo Layout")];

    public ConfigAction Read(ActionFields f)
    {
        f.Allow();
        return f.Type == "window.undo" ? new UndoLayoutAction() : new TidyAction();
    }

    public IReadOnlyList<KeyValuePair<string, JsonNode>> Write(ConfigAction action) => [];

    public IReadOnlyList<JsonObject> Schema(string type) => [ActionSchema.Variant(type, new JsonObject())];

    /// `window-tidy` and `window-undo` (spec v24).
    public ConfigAction? BuiltIn(string type, string? value) => value is not null ? null : type == "window.undo" ? new UndoLayoutAction() : new TidyAction();

    public IReadOnlyList<string?> BuiltInValues(string type) => [null];

    public ActionPlan Plan(ConfigAction action, PlanContext context) =>
        new ActionPlan.Window(action is UndoLayoutAction ? new WindowCommand.UndoLayout() : new WindowCommand.Tidy());
}
