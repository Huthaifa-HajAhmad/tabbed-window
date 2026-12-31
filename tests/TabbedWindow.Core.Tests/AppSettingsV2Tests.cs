using TabbedWindow.Core;
using Xunit;

namespace TabbedWindow.Core.Tests;

public sealed class AppSettingsV2Tests
{
    [Fact]
    public void DefaultSettings_V2_HasExpectedDefaults()
    {
        AppSettings defaults = AppSettings.Default;

        Assert.Equal(2, AppSettings.CurrentVersion);
        Assert.Equal(2, defaults.Version);
        Assert.Equal(TabStripStyle.Connected, defaults.TabStyle);
        Assert.Equal(75, defaults.TintOpacityPercent);
        Assert.Null(defaults.AccentColorHex);
        Assert.True(defaults.HoverPreviewsEnabled);
        Assert.False(defaults.AutoGroupingEnabled);
        Assert.NotNull(defaults.AutoGroupingRules);
        Assert.Empty(defaults.AutoGroupingRules);
        Assert.Equal("Win+Alt+Space", defaults.Hotkeys.CommandPalette);
    }

    [Theory]
    [InlineData(null, "Win+Alt+Z")] // Settings files from before this shortcut existed.
    [InlineData(" ", "")] // The user wants no shortcut.
    [InlineData(" Win+Alt+Y ", "Win+Alt+Y")]
    public void Validate_ReopenShortcut_CanBeMissingOrTurnedOff(string? saved, string expected)
    {
        AppSettings raw = AppSettings.Default with { Hotkeys = HotkeyConfig.Default with { ReopenGroup = saved! } };

        SettingsValidationResult result = AppSettingsValidator.Validate(raw);

        Assert.Equal(expected, result.Settings.Hotkeys.ReopenGroup);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Validate_V1Settings_MigratesSilentlyToV2WithZeroWarnings()
    {
        AppSettings v1 = new(
            Version: 1,
            InactiveMode: InactiveWindowMode.AlwaysMinimized,
            BackdropTier: BackdropTier.SystemTransient,
            StripGapDips: 4,
            GroupingModifier: GroupingModifier.Ctrl,
            ExcludedProcesses: ["explorer.exe", "WindowsTerminal.exe", "Notepad.exe"],
            Hotkeys: new HotkeyConfig(
                "Win+Alt+PgDn", "Win+Alt+PgUp", "Win+Alt+Shift+PgUp", "Win+Alt+Shift+PgDn",
                "Win+Alt+J", "Win+Alt+O", "Win+Alt+U", string.Empty));

        SettingsValidationResult result = AppSettingsValidator.Validate(v1);

        Assert.Equal(2, result.Settings.Version);
        Assert.Empty(result.Warnings);
        Assert.Equal(4, result.Settings.StripGapDips);
        Assert.Equal(TabStripStyle.Connected, result.Settings.TabStyle);
        Assert.Equal(75, result.Settings.TintOpacityPercent);
        Assert.True(result.Settings.HoverPreviewsEnabled);
        Assert.False(result.Settings.AutoGroupingEnabled);
        Assert.Empty(result.Settings.AutoGroupingRules!);
        Assert.Equal("Win+Alt+Space", result.Settings.Hotkeys.CommandPalette);
    }

    [Fact]
    public void Validate_OutOfRangeV2Fields_ClampsAndFallsBackWithWarnings()
    {
        Guid ruleId = Guid.NewGuid();
        AppSettings raw = new(
            Version: 99,
            InactiveMode: InactiveWindowMode.AlwaysMinimized,
            BackdropTier: BackdropTier.SystemTransient,
            StripGapDips: 0,
            GroupingModifier: GroupingModifier.Ctrl,
            ExcludedProcesses: [],
            Hotkeys: HotkeyConfig.Default with { CommandPalette = "Ctrl+Shift+Tab" },
            TabStyle: (TabStripStyle)42,
            TintOpacityPercent: 180,
            AccentColorHex: "not-a-color",
            HoverPreviewsEnabled: true,
            AutoGroupingEnabled: true,
            AutoGroupingRules:
            [
                new AutoGroupingRule(ruleId, "  Work Docs ", true, @"C:\Apps\Code.EXE", "  Repo  "),
                new AutoGroupingRule(Guid.NewGuid(), "Empty", true, "   ", null)
            ]);

        SettingsValidationResult result = AppSettingsValidator.Validate(raw);

        Assert.Equal(2, result.Settings.Version);
        Assert.Equal(TabStripStyle.Connected, result.Settings.TabStyle);
        Assert.Equal(100, result.Settings.TintOpacityPercent);
        Assert.Null(result.Settings.AccentColorHex);
        Assert.Equal("Win+Alt+Space", result.Settings.Hotkeys.CommandPalette);
        AutoGroupingRule kept = Assert.Single(result.Settings.AutoGroupingRules!);
        Assert.Equal(ruleId, kept.Id);
        Assert.Equal("Work Docs", kept.Name);
        Assert.Equal("code.exe", kept.ProcessName);
        Assert.Equal("Repo", kept.TitleContains);
        Assert.True(result.Warnings.Count >= 5);
    }

    [Theory]
    [InlineData("#2563eb", "#2563EB")]
    [InlineData("  7c3aed  ", "#7C3AED")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("#123", null)]
    [InlineData("#GGGGGG", null)]
    public void TabColorValidator_NormalizesOrRejectsHex(string? input, string? expected)
    {
        bool ok = TabColorValidator.TryNormalizeHex(input, out string? normalized);

        if (expected is null)
        {
            Assert.False(ok);
            Assert.Null(normalized);
        }
        else
        {
            Assert.True(ok);
            Assert.Equal(expected, normalized);
        }
    }

    [Fact]
    public void Validate_ValidAccentColorAndNegativeTint_NormalizesAndClamps()
    {
        AppSettings raw = AppSettings.Default with
        {
            TintOpacityPercent = -20,
            AccentColorHex = "2563eb",
            TabStyle = TabStripStyle.Compact
        };

        SettingsValidationResult result = AppSettingsValidator.Validate(raw);

        Assert.Equal(0, result.Settings.TintOpacityPercent);
        Assert.Equal("#2563EB", result.Settings.AccentColorHex);
        Assert.Equal(TabStripStyle.Compact, result.Settings.TabStyle);
        Assert.Single(result.Warnings);
    }

    [Fact]
    public void Validate_EmptyRule_WarnsWithoutItsName()
    {
        // Problem reports contain the warnings. The name of a rule can be private.
        AppSettings raw = AppSettings.Default with { AutoGroupingRules = [new AutoGroupingRule(Guid.NewGuid(), "Secret client", true, null, null)] };

        SettingsValidationResult result = AppSettingsValidator.Validate(raw);

        Assert.DoesNotContain("Secret client", Assert.Single(result.Warnings), StringComparison.Ordinal);
    }
}
