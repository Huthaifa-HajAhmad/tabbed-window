using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace TabbedWindow.Settings;

/// <summary>Slider for whole numbers that also shows its value, for example "7 px".</summary>
public sealed partial class LabeledSlider : UserControl
{
    public event Action? ValueChanged;

    public string Unit { get; set; } = " px";
    public int Minimum { get => (int)Track.Minimum; set => Track.Minimum = value; }
    public int Maximum { get => (int)Track.Maximum; set => Track.Maximum = value; }
    public int Step { get => (int)Track.StepFrequency; set => Track.StepFrequency = value; }

    public int Value
    {
        get => (int)Math.Round(Track.Value);
        set { Track.Value = value; ShowValue(); }
    }

    public LabeledSlider()
    {
        InitializeComponent();
        Loaded += (_, _) => AutomationProperties.SetName(Track, AutomationProperties.GetName(this));
    }

    private void OnTrackChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        ShowValue();
        ValueChanged?.Invoke();
    }

    private void ShowValue() => ValueText.Text = $"{Value}{Unit}";
}
