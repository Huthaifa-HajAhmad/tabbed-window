namespace TabbedWindow.Core;

/// <summary>
/// Modifier key held while dragging a window onto another window's top edge to group it.
/// Shift is intentionally omitted because PowerToys FancyZones uses Shift for zone snapping.
/// </summary>
public enum GroupingModifier
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    CtrlAlt = 3
}

public static class GroupingModifiers
{
    /// <summary>The first words of the sentence that explains how to group windows.</summary>
    public static string DescribeDrag(this GroupingModifier modifier) => modifier switch
    {
        GroupingModifier.None => "Drag",
        GroupingModifier.CtrlAlt => "Hold Ctrl+Alt and drag",
        _ => $"Hold {modifier} and drag"
    };
}

/// <summary>
/// Configurable global shortcut strings stored in settings.json.
/// Empty string disables a shortcut without affecting others.
/// </summary>
public sealed record HotkeyConfig(
    string NextTab,
    string PreviousTab,
    string MoveTabLeft,
    string MoveTabRight,
    string GroupWith,
    string ShowOverflow,
    string DetachTab,
    string UngroupGroup,
    string CommandPalette = "Win+Alt+Space",
    string ReopenGroup = "Win+Alt+Z")
{
    public static HotkeyConfig Default { get; } = new(
        NextTab: "Win+Alt+PgDn",
        PreviousTab: "Win+Alt+PgUp",
        MoveTabLeft: "Win+Alt+Shift+PgUp",
        MoveTabRight: "Win+Alt+Shift+PgDn",
        GroupWith: "Win+Alt+J",
        ShowOverflow: "Win+Alt+O",
        DetachTab: "Win+Alt+U",
        UngroupGroup: string.Empty,
        CommandPalette: "Win+Alt+Space");
}

/// <summary>
/// Versioned user settings stored in %LOCALAPPDATA%\TabbedWindow\settings.json.
/// Defaults match the project owner's decisions.
/// </summary>
public sealed record AppSettings(
    int Version,
    InactiveWindowMode InactiveMode,
    BackdropTier BackdropTier,
    int StripGapDips,
    GroupingModifier GroupingModifier,
    IReadOnlyList<string> ExcludedProcesses,
    HotkeyConfig Hotkeys,
    TabStripStyle TabStyle = TabStripStyle.Connected,
    int TintOpacityPercent = 75,
    string? AccentColorHex = null,
    bool HoverPreviewsEnabled = true,
    bool AutoGroupingEnabled = false,
    IReadOnlyList<AutoGroupingRule>? AutoGroupingRules = null,
    UpdateCheckPolicy UpdatePolicy = UpdateCheckPolicy.Manual,
    TabLook? Look = null)
{
    public const int CurrentVersion = 2;

    public static AppSettings Default { get; } = new(
        Version: CurrentVersion,
        InactiveMode: InactiveWindowMode.AlwaysMinimized,
        BackdropTier: BackdropTier.SolidThemed,
        StripGapDips: 0,
        GroupingModifier: GroupingModifier.Ctrl,
        ExcludedProcesses: ProcessExclusionMatcher.DefaultExcludedProcesses,
        Hotkeys: HotkeyConfig.Default,
        TabStyle: TabStripStyle.Connected,
        TintOpacityPercent: 75,
        AccentColorHex: null,
        HoverPreviewsEnabled: true,
        AutoGroupingEnabled: false,
        AutoGroupingRules: [],
        UpdatePolicy: UpdateCheckPolicy.Manual,
        Look: new TabLook());
}

public sealed record SettingsValidationResult(AppSettings Settings, IReadOnlyList<string> Warnings);

/// <summary>
/// Validates settings once at load time, clamping out-of-range values and falling back safely
/// with plain-English warnings so a bad edit never crashes the agent.
/// </summary>
public static class AppSettingsValidator
{
    public static bool IsConflictingModifier(string? rawModifier) =>
        rawModifier is not null && rawModifier.Trim().Equals("Shift", StringComparison.OrdinalIgnoreCase);

    public static SettingsValidationResult Validate(AppSettings? raw, string? rawGroupingModifier = null)
    {
        List<string> warnings = [];
        if (raw is null)
        {
            warnings.Add("Settings file was empty or invalid; using safe defaults.");
            return new SettingsValidationResult(AppSettings.Default, warnings);
        }

        if (raw.Version is not 1 and not AppSettings.CurrentVersion)
        {
            warnings.Add($"Settings version {raw.Version} normalized to {AppSettings.CurrentVersion}.");
        }

        InactiveWindowMode mode = ValidateInactiveMode(raw.InactiveMode, warnings);
        BackdropTier tier = ValidateBackdropTier(raw.BackdropTier, warnings);
        int gap = ValidateStripGap(raw.StripGapDips, warnings);
        GroupingModifier modifier = ValidateModifier(raw.GroupingModifier, rawGroupingModifier, warnings);
        IReadOnlyList<string> excluded = ValidateExcludedProcesses(raw.ExcludedProcesses);
        HotkeyConfig hotkeys = ValidateHotkeys(raw.Hotkeys, warnings);
        TabStripStyle tabStyle = ValidateTabStyle(raw.TabStyle, warnings);
        int tintOpacity = ValidateTintOpacity(raw.TintOpacityPercent, warnings);
        string? accentHex = ValidateAccentHex(raw.AccentColorHex, warnings);
        IReadOnlyList<AutoGroupingRule> rules = ValidateRules(raw.AutoGroupingRules, warnings);
        UpdateCheckPolicy updatePolicy = ValidateUpdatePolicy(raw.UpdatePolicy, warnings);

        AppSettings clean = new(
            AppSettings.CurrentVersion, mode, tier, gap, modifier, excluded, hotkeys,
            tabStyle, tintOpacity, accentHex, raw.HoverPreviewsEnabled, raw.AutoGroupingEnabled, rules, updatePolicy,
            TabLookValidator.Validate(raw.Look, warnings));
        return new SettingsValidationResult(clean, warnings);
    }

    private static UpdateCheckPolicy ValidateUpdatePolicy(UpdateCheckPolicy value, List<string> warnings)
    {
        if (Enum.IsDefined(value)) { return value; }
        warnings.Add($"Invalid updatePolicy '{value}'; fell back to Manual.");
        return UpdateCheckPolicy.Manual;
    }

    private static InactiveWindowMode ValidateInactiveMode(InactiveWindowMode value, List<string> warnings)
    {
        if (Enum.IsDefined(value)) { return value; }
        warnings.Add($"Invalid inactiveMode '{value}'; fell back to AlwaysMinimized.");
        return InactiveWindowMode.AlwaysMinimized;
    }

    private static BackdropTier ValidateBackdropTier(BackdropTier value, List<string> warnings)
    {
        if (Enum.IsDefined(value)) { return value; }
        warnings.Add($"Invalid backdropTier '{value}'; fell back to SolidThemed.");
        return BackdropTier.SolidThemed;
    }

    private static int ValidateStripGap(int value, List<string> warnings)
    {
        int clamped = Math.Clamp(value, 0, StripGeometry.MaxStripGapDips);
        if (clamped != value)
        {
            warnings.Add($"stripGapDips {value} clamped to {clamped} (allowed: 0..{StripGeometry.MaxStripGapDips}).");
        }

        return clamped;
    }

    private static GroupingModifier ValidateModifier(
        GroupingModifier value,
        string? rawModifier,
        List<string> warnings)
    {
        if (IsConflictingModifier(rawModifier))
        {
            warnings.Add("groupingModifier 'Shift' conflicts with PowerToys FancyZones; fell back to Ctrl.");
            return GroupingModifier.Ctrl;
        }

        if (Enum.IsDefined(value)) { return value; }
        warnings.Add($"Invalid groupingModifier '{value}'; fell back to Ctrl.");
        return GroupingModifier.Ctrl;
    }

    private static IReadOnlyList<string> ValidateExcludedProcesses(IReadOnlyList<string>? raw)
    {
        if (raw is null)
        {
            return ProcessExclusionMatcher.DefaultExcludedProcesses;
        }

        List<string> normalized = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < raw.Count; i++)
        {
            string? entry = ProcessExclusionMatcher.NormalizeEntry(raw[i]);
            if (entry is not null && seen.Add(entry))
            {
                normalized.Add(entry);
            }
        }

        return normalized;
    }

    private static HotkeyConfig ValidateHotkeys(HotkeyConfig? raw, List<string> warnings)
    {
        if (raw is null)
        {
            warnings.Add("Missing hotkeys section; using default Win+Alt shortcuts.");
            return HotkeyConfig.Default;
        }

        HotkeyConfig def = HotkeyConfig.Default;
        return new HotkeyConfig(
            NextTab: NormalizeHotkey("nextTab", raw.NextTab, def.NextTab, warnings),
            PreviousTab: NormalizeHotkey("previousTab", raw.PreviousTab, def.PreviousTab, warnings),
            MoveTabLeft: NormalizeHotkey("moveTabLeft", raw.MoveTabLeft, def.MoveTabLeft, warnings),
            MoveTabRight: NormalizeHotkey("moveTabRight", raw.MoveTabRight, def.MoveTabRight, warnings),
            GroupWith: NormalizeHotkey("groupWith", raw.GroupWith, def.GroupWith, warnings),
            ShowOverflow: NormalizeHotkey("showOverflow", raw.ShowOverflow, def.ShowOverflow, warnings),
            DetachTab: NormalizeHotkey("detachTab", raw.DetachTab, def.DetachTab, warnings),
            UngroupGroup: raw.UngroupGroup?.Trim() ?? string.Empty,
            CommandPalette: NormalizeHotkey("commandPalette", raw.CommandPalette, def.CommandPalette, warnings),
            ReopenGroup: raw.ReopenGroup?.Trim() ?? def.ReopenGroup);
    }

    private static TabStripStyle ValidateTabStyle(TabStripStyle value, List<string> warnings)
    {
        if (Enum.IsDefined(value)) { return value; }
        warnings.Add($"Invalid tabStyle '{value}'; fell back to Connected.");
        return TabStripStyle.Connected;
    }

    private static int ValidateTintOpacity(int value, List<string> warnings)
    {
        int clamped = Math.Clamp(value, 0, 100);
        if (clamped != value)
        {
            warnings.Add($"tintOpacityPercent {value} clamped to {clamped} (allowed: 0..100).");
        }

        return clamped;
    }

    private static string? ValidateAccentHex(string? raw, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return null; }
        if (TabColorValidator.TryNormalizeHex(raw, out string? normalized)) { return normalized; }
        warnings.Add($"Invalid accentColorHex '{raw}'; fell back to default accent.");
        return null;
    }

    private static List<AutoGroupingRule> ValidateRules(IReadOnlyList<AutoGroupingRule>? raw, List<string> warnings)
    {
        if (raw is null || raw.Count == 0) { return []; }
        List<AutoGroupingRule> clean = [];
        HashSet<Guid> seenIds = [];
        for (int i = 0; i < raw.Count; i++)
        {
            AutoGroupingRule r = raw[i];
            string? proc = ProcessExclusionMatcher.NormalizeEntry(r.ProcessName);
            string? title = string.IsNullOrWhiteSpace(r.TitleContains) ? null : r.TitleContains.Trim();
            if (proc is null && title is null)
            {
                warnings.Add($"Skipped auto-grouping rule {i + 1}: it names no app and no title.");
                continue;
            }

            Guid id = r.Id == Guid.Empty || !seenIds.Add(r.Id) ? Guid.NewGuid() : r.Id;
            string name = string.IsNullOrWhiteSpace(r.Name) ? (proc ?? title ?? "Rule") : r.Name.Trim();
            clean.Add(new AutoGroupingRule(id, name, r.Enabled, proc, title));
        }

        return clean;
    }

    private static string NormalizeHotkey(string name, string? raw, string fallback, List<string> warnings)
    {
        string trimmed = raw?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            warnings.Add($"Hotkey '{name}' was blank; reset to '{fallback}'.");
            return fallback;
        }

        if (trimmed.Equals("Ctrl+Tab", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Ctrl+Shift+Tab", StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add($"Hotkey '{name}' ('{trimmed}') conflicts with app tab switching; reset to '{fallback}'.");
            return fallback;
        }

        return trimmed;
    }
}
