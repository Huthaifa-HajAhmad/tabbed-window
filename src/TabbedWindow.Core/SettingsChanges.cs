namespace TabbedWindow.Core;

/// <summary>Parts of the settings, as the activity log names them.</summary>
[Flags]
public enum SettingsAreas
{
    None = 0,
    Theme = 1,
    LightOrDark = 2,
    AccentColor = 4,
    TabStyle = 8,
    StripBackground = 16,
    TabDetails = 32,
    Behavior = 64,
    Shortcuts = 128,
    Rules = 256,
    ExcludedApps = 512,
    Updates = 1024
}

/// <summary>Finds which parts of the settings differ. The result holds no values, because rules and app names are private.</summary>
public static class SettingsChanges
{
    private static readonly (SettingsAreas Area, string Name, Func<AppSettings, AppSettings, bool> Differs)[] s_areas =
    [
        (SettingsAreas.Theme, "theme", (a, b) => Look(a).Theme != Look(b).Theme),
        (SettingsAreas.LightOrDark, "light or dark", (a, b) => Look(a).Mode != Look(b).Mode),
        (SettingsAreas.AccentColor, "accent color", (a, b) => a.AccentColorHex != b.AccentColorHex),
        (SettingsAreas.TabStyle, "tab style", (a, b) => a.TabStyle != b.TabStyle),
        (SettingsAreas.StripBackground, "strip background", (a, b) => (a.BackdropTier, a.TintOpacityPercent) != (b.BackdropTier, b.TintOpacityPercent)),
        (SettingsAreas.TabDetails, "tab details", (a, b) => a.StripGapDips != b.StripGapDips || Look(a) with { Theme = Look(b).Theme, Mode = Look(b).Mode } != Look(b)),
        (SettingsAreas.Behavior, "behavior", (a, b) => (a.InactiveMode, a.GroupingModifier, a.HoverPreviewsEnabled) != (b.InactiveMode, b.GroupingModifier, b.HoverPreviewsEnabled)),
        (SettingsAreas.Shortcuts, "shortcuts", (a, b) => a.Hotkeys != b.Hotkeys),
        (SettingsAreas.Rules, "rules", (a, b) => a.AutoGroupingEnabled != b.AutoGroupingEnabled || !(a.AutoGroupingRules ?? []).SequenceEqual(b.AutoGroupingRules ?? [])),
        (SettingsAreas.ExcludedApps, "excluded apps", (a, b) => !a.ExcludedProcesses.SequenceEqual(b.ExcludedProcesses)),
        (SettingsAreas.Updates, "updates", (a, b) => a.UpdatePolicy != b.UpdatePolicy)
    ];

    public static SettingsAreas Find(AppSettings before, AppSettings after)
    {
        SettingsAreas found = SettingsAreas.None;
        foreach ((SettingsAreas area, _, Func<AppSettings, AppSettings, bool> differs) in s_areas) { if (differs(before, after)) { found |= area; } }
        return found;
    }

    public static string Describe(SettingsAreas areas) => string.Join(", ", s_areas.Where(a => areas.HasFlag(a.Area)).Select(a => a.Name));

    private static TabLook Look(AppSettings settings) => settings.Look ?? new TabLook();
}
