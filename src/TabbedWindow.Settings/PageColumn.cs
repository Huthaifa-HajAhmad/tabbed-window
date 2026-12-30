using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace TabbedWindow.Settings;

/// <summary>
/// The column that holds the rows of a page inside a ScrollViewer. It fills the whole width and centers a
/// column with a limited width in it. The limit must not be on the direct child of the ScrollViewer: at some window
/// sizes, WinUI then places that child too far to the right and cuts it off.
/// </summary>
[ContentProperty(Name = nameof(Rows))]
public sealed partial class PageColumn : Grid
{
    private readonly StackPanel _column = new() { Spacing = 4, MaxWidth = 760, Padding = new Thickness(0, 0, 16, 24) };

    public PageColumn() => Children.Add(_column);

    public UIElementCollection Rows => _column.Children;
}
