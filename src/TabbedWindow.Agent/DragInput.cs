using TabbedWindow.Core;
using TabbedWindow.Platform;

namespace TabbedWindow.Agent;

/// <summary>The mouse and the keys that a drag depends on. Tests use their own values here.</summary>
internal sealed record DragInput(
    Func<(int X, int Y)?> GetCursor,
    Func<bool> IsMouseButtonDown,
    Func<bool> IsEscapeDown,
    Func<GroupingModifier, bool> IsModifierDown)
{
    public static DragInput Windows { get; } = new(
        () => WindowEligibilityInspector.TryGetCursorPosition(out int x, out int y) ? (x, y) : null,
        WindowEligibilityInspector.IsPrimaryMouseButtonDown,
        WindowEligibilityInspector.IsEscapeDown,
        WindowEligibilityInspector.IsModifierDown);
}
