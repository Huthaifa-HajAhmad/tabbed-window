using WindowsTabber.Core;
using Xunit;

namespace WindowsTabber.Core.Tests;

public sealed class AppSettingsTests
{
    [Fact]
    public void DefaultSettings_MatchLockedOwnerDecisions()
    {
        AppSettings defaults = AppSettings.Default;

        Assert.Equal(AppSettings.CurrentVersion, defaults.Version);
        Assert.Equal(InactiveWindowMode.AlwaysMinimized, defaults.InactiveMode);
        Assert.Equal(BackdropTier.SystemTransient, defaults.BackdropTier);
        Assert.Equal(0, defaults.StripGapDips);
        Assert.Equal(GroupingModifier.Ctrl, defaults.GroupingModifier);
        Assert.Equal(["explorer.exe", "WindowsTerminal.exe", "Notepad.exe"], defaults.ExcludedProcesses);
        Assert.Equal("Win+Alt+PgDn", defaults.Hotkeys.NextTab);
        Assert.Equal("Win+Alt+PgUp", defaults.Hotkeys.PreviousTab);
        Assert.Equal("Win+Alt+Shift+PgUp", defaults.Hotkeys.MoveTabLeft);
        Assert.Equal("Win+Alt+Shift+PgDn", defaults.Hotkeys.MoveTabRight);
        Assert.Equal("Win+Alt+J", defaults.Hotkeys.GroupWith);
        Assert.Equal("Win+Alt+O", defaults.Hotkeys.ShowOverflow);
        Assert.Equal("Win+Alt+U", defaults.Hotkeys.DetachTab);
        Assert.Equal(string.Empty, defaults.Hotkeys.UngroupGroup);
    }

    [Fact]
    public void Validate_NullRaw_ReturnsDefaultsWithWarning()
    {
        SettingsValidationResult result = AppSettingsValidator.Validate(null);

        Assert.Equal(AppSettings.Default.BackdropTier, result.Settings.BackdropTier);
        Assert.Equal(AppSettings.Default.InactiveMode, result.Settings.InactiveMode);
        Assert.NotEmpty(result.Warnings);
    }

    [Fact]
    public void Validate_OutOfRangeGapAndInvalidEnums_ClampsAndFallsBackWithWarnings()
    {
        AppSettings invalid = new(
            Version: 99,
            InactiveMode: (InactiveWindowMode)42,
            BackdropTier: (BackdropTier)9,
            StripGapDips: 40,
            GroupingModifier: (GroupingModifier)77,
            ExcludedProcesses: ["  EXPLORER ", @"C:\Windows\notepad.exe", "explorer.exe", ""],
            Hotkeys: new HotkeyConfig("Ctrl+Tab", "Win+Alt+PgUp", " ", "Win+Alt+Shift+PgDn", "Win+Alt+J", "Win+Alt+O", "Win+Alt+U", ""));

        SettingsValidationResult result = AppSettingsValidator.Validate(invalid);

        Assert.Equal(AppSettings.CurrentVersion, result.Settings.Version);
        Assert.Equal(InactiveWindowMode.AlwaysMinimized, result.Settings.InactiveMode);
        Assert.Equal(BackdropTier.SystemTransient, result.Settings.BackdropTier);
        Assert.Equal(StripGeometry.MaxStripGapDips, result.Settings.StripGapDips);
        Assert.Equal(GroupingModifier.Ctrl, result.Settings.GroupingModifier);
        Assert.Equal(["explorer.exe", "notepad.exe"], result.Settings.ExcludedProcesses);
        Assert.Equal("Win+Alt+PgDn", result.Settings.Hotkeys.NextTab);
        Assert.True(result.Warnings.Count >= 4);
    }

    [Fact]
    public void Validate_ExplicitEmptyExclusionList_IsPreservedSoUserCanOverrideDefaults()
    {
        AppSettings custom = AppSettings.Default with { ExcludedProcesses = [] };

        SettingsValidationResult result = AppSettingsValidator.Validate(custom);

        Assert.Empty(result.Settings.ExcludedProcesses);
    }

    [Fact]
    public void Validate_NegativeGap_ClampsToZero()
    {
        AppSettings custom = AppSettings.Default with { StripGapDips = -5 };

        SettingsValidationResult result = AppSettingsValidator.Validate(custom);

        Assert.Equal(0, result.Settings.StripGapDips);
        Assert.NotEmpty(result.Warnings);
    }

    [Theory]
    [InlineData("explorer.exe", true)]
    [InlineData(@"C:\Windows\Explorer.EXE", true)]
    [InlineData("WindowsTerminal", true)]
    [InlineData(@"C:\Program Files\WindowsApps\wt\WindowsTerminal.exe", true)]
    [InlineData("NOTEPAD.EXE", true)]
    [InlineData("msedge.exe", false)]
    [InlineData("chrome.exe", false)]
    [InlineData("firefox.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ProcessExclusionMatcher_DefaultList_ExcludesShellTabbedAppsAndAllowsBrowsers(string? processName, bool expectedExcluded)
    {
        bool excluded = ProcessExclusionMatcher.IsExcluded(processName, ProcessExclusionMatcher.DefaultExcludedProcesses);

        Assert.Equal(expectedExcluded, excluded);
    }

    [Fact]
    public void IsConflictingModifier_FlagsShiftForFancyZones()
    {
        Assert.True(AppSettingsValidator.IsConflictingModifier("Shift"));
        Assert.True(AppSettingsValidator.IsConflictingModifier(" shift "));
        Assert.False(AppSettingsValidator.IsConflictingModifier("Ctrl"));
    }
}
