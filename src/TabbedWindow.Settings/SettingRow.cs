using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace TabbedWindow.Settings;

/// <summary>
/// One setting: a title and a short explanation on the left, the control on the right.
/// All pages use it, so every control lines up. Its look is defined in Styles.xaml.
/// </summary>
public sealed partial class SettingRow : ContentControl
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(string), typeof(SettingRow), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description), typeof(string), typeof(SettingRow), new PropertyMetadata(string.Empty, (row, _) => ((SettingRow)row).HideEmptyDescription()));

    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        HideEmptyDescription();

        // Screen readers read this name when the control on the right gets the focus.
        // A button already has its own text as its name, so it gets only the explanation.
        if (Content is Button { Content: string } button) { AutomationProperties.SetHelpText(button, $"{Header}. {Description}"); }
        else if (Content is DependencyObject control && string.IsNullOrEmpty(AutomationProperties.GetName(control)))
        {
            AutomationProperties.SetName(control, Header);
            AutomationProperties.SetHelpText(control, Description);
        }
    }

    private void HideEmptyDescription()
    {
        if (GetTemplateChild("DescriptionText") is TextBlock text)
        {
            text.Visibility = string.IsNullOrEmpty(Description) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
