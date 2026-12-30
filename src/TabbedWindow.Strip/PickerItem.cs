using TabbedWindow.Core;

namespace TabbedWindow.Strip;

/// <summary>
/// One row in the search popup. The subtitle is shown on the right, for example a shortcut or app name.
/// Rows with the same section must be next to each other; the section name is drawn once above them.
/// The icon is a function because app icons are loaded in the background and can arrive later.
/// </summary>
public sealed record PickerItem(
    string Id,
    string Title,
    string Subtitle,
    bool IsHighlighted = false,
    string Section = "",
    string Glyph = "",
    Func<IconBitmapData?>? Icon = null);
