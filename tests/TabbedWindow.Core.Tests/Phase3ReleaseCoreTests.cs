using TabbedWindow.Core;
using Xunit;

namespace TabbedWindow.Core.Tests;

public sealed class Phase3ReleaseCoreTests
{
    private const string ValidSha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData("1.0.1", "1.0.0", 1)]
    [InlineData("1.0.0", "1.0.0", 0)]
    [InlineData("0.9.9", "1.0.0", -1)]
    [InlineData("1.0.0", "1.0.0-rc.1", 1)]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.1", 1)]
    [InlineData("1.0.0-alpha.1", "1.0.0-beta.1", -1)]
    [InlineData("v1.2.0", "1.1.9", 1)]
    public void SemVerComparer_OrdersStableAndPrereleaseVersions(string a, string b, int expectedSign)
    {
        bool ok = SemVerComparer.TryCompare(a, b, out int cmp);
        Assert.True(ok);
        Assert.Equal(expectedSign, Math.Sign(cmp));
    }

    [Fact]
    public void UpdateManifestValidator_AcceptsValidGitHubHttpsManifest()
    {
        UpdateManifest manifest = new(
            SchemaVersion: 1,
            Version: "1.1.0",
            PublishedAtUtc: new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero),
            InstallerUrl: "https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/download/v1.1.0/TabbedWindow-1.1.0-win-x64-setup.exe",
            InstallerSha256: ValidSha256,
            PortableZipUrl: "https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/download/v1.1.0/TabbedWindow-1.1.0-win-x64-portable.zip",
            PortableZipSha256: ValidSha256,
            ReleaseNotesUrl: "https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/tag/v1.1.0",
            MinimumOsBuild: 22000);

        UpdateManifestValidationResult result = UpdateManifestValidator.Validate(manifest, "1.0.0", 28000);

        Assert.True(result.IsValid);
        Assert.True(result.IsUpdateAvailable);
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData("http://github.com/Huthaifa-HajAhmad/tabbed-window/releases/download/v1.1.0/setup.exe", ValidSha256, "1.1.0", 22000)]
    [InlineData("file:///C:/temp/setup.exe", ValidSha256, "1.1.0", 22000)]
    [InlineData("https://evil.example.com/setup.exe", ValidSha256, "1.1.0", 22000)]
    [InlineData("https://user:pass@github.com/Huthaifa-HajAhmad/tabbed-window/releases/download/v1.1.0/setup.exe", ValidSha256, "1.1.0", 22000)]
    [InlineData("https://github.com:8443/Huthaifa-HajAhmad/tabbed-window/releases/download/v1.1.0/setup.exe", ValidSha256, "1.1.0", 22000)]
    [InlineData("https://github.com/other/repo/releases/download/v1.1.0/setup.exe", ValidSha256, "1.1.0", 22000)]
    [InlineData("https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/download/v1.1.0/setup.exe", "abcd", "1.1.0", 22000)]
    [InlineData("https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/download/v1.1.0/setup.exe", ValidSha256, "1.0.0", 22000)]
    [InlineData("https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/download/v1.1.0/setup.exe", ValidSha256, "0.9.0", 22000)]
    [InlineData("https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/download/v1.1.0/setup.exe", ValidSha256, "1.1.0", 30000)]
    public void UpdateManifestValidator_RejectsUnsafeOrStaleManifests(
        string installerUrl,
        string sha256,
        string version,
        int minOsBuild)
    {
        UpdateManifest manifest = new(
            SchemaVersion: 1,
            Version: version,
            PublishedAtUtc: DateTimeOffset.UtcNow,
            InstallerUrl: installerUrl,
            InstallerSha256: sha256,
            PortableZipUrl: null,
            PortableZipSha256: null,
            ReleaseNotesUrl: null,
            MinimumOsBuild: minOsBuild);

        UpdateManifestValidationResult result = UpdateManifestValidator.Validate(manifest, "1.0.0", 28000);

        Assert.False(result.IsUpdateAvailable);
        if (version is "1.0.0" or "0.9.0")
        {
            Assert.True(result.IsValid);
        }
        else
        {
            Assert.False(result.IsValid);
            Assert.False(string.IsNullOrWhiteSpace(result.Error));
        }
    }

    [Fact]
    public void UpdateManifestValidator_RejectsAsymmetricPortableOrUnsafeReleaseNotes()
    {
        const string okInstaller = "https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/download/v1.1.0/setup.exe";
        const string okZip = "https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/download/v1.1.0/portable.zip";

        UpdateManifest zipNoHash = new(1, "1.1.0", DateTimeOffset.UtcNow, okInstaller, ValidSha256, okZip, null, null, 22000);
        Assert.False(UpdateManifestValidator.Validate(zipNoHash, "1.0.0", 28000).IsValid);

        UpdateManifest hashNoZip = new(1, "1.1.0", DateTimeOffset.UtcNow, okInstaller, ValidSha256, null, ValidSha256, null, 22000);
        Assert.False(UpdateManifestValidator.Validate(hashNoZip, "1.0.0", 28000).IsValid);

        UpdateManifest badNotes = new(1, "1.1.0", DateTimeOffset.UtcNow, okInstaller, ValidSha256, null, null, "https://evil.example.com/notes", 22000);
        Assert.False(UpdateManifestValidator.Validate(badNotes, "1.0.0", 28000).IsValid);
    }

    [Fact]
    public void DiagnosticsRedactor_RedactsPathsAndWindowTitlesByDefault()
    {
        string userProfile = @"C:\Users\AliceSmith";
        string rawText = @"Crash in c:\users\alicesmith\Documents\Secret.txt; json=""C:\\Users\\AliceSmith\\app.json""; slash=C:/Users/AliceSmith/log.txt";
        string redactedPath = DiagnosticsRedactor.RedactText(rawText, userProfile);
        Assert.DoesNotContain("alicesmith", redactedPath, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"<USERPROFILE>\Documents\Secret.txt", redactedPath);
        Assert.Contains(@"<USERPROFILE>\\app.json", redactedPath);
        Assert.Contains("<USERPROFILE>/log.txt", redactedPath);

        AppSettings settings = AppSettings.Default with
        {
            AutoGroupingRules = [new AutoGroupingRule(Guid.NewGuid(), "Work", true, "code.exe", "Confidential Project")]
        };

        AppSettings sanitizedDefault = DiagnosticsRedactor.SanitizeSettings(settings, includeWindowTitles: false);
        Assert.Equal("[redacted]", sanitizedDefault.AutoGroupingRules![0].TitleContains);
        Assert.Equal("[redacted]", DiagnosticsRedactor.RedactTitle("Salary Sheet.xlsx", includeWindowTitles: false));

        AppSettings sanitizedOptIn = DiagnosticsRedactor.SanitizeSettings(settings, includeWindowTitles: true);
        Assert.Equal("Confidential Project", sanitizedOptIn.AutoGroupingRules![0].TitleContains);
        Assert.Equal("Salary Sheet.xlsx", DiagnosticsRedactor.RedactTitle("Salary Sheet.xlsx", includeWindowTitles: true));
    }

    [Fact]
    public void DiagnosticsRedactor_RemovesRuleNames_BecauseARuleWithoutANameIsNamedAfterItsTitleFilter()
    {
        AppSettings settings = AppSettingsValidator.Validate(AppSettings.Default with
        {
            AutoGroupingRules = [new AutoGroupingRule(Guid.NewGuid(), "", true, null, "Salary 2026")]
        }).Settings;
        DiagnosticsTabEntry tab = new(1, "code.exe", "Salary 2026.xlsx", true, false, false, null, "Salary 2026");
        DiagnosticsGroupEntry group = new(Guid.NewGuid(), GroupDisplayMode.Normal, [tab, tab with { AutoGroupedRuleName = null }]);

        AppSettings cleanSettings = DiagnosticsRedactor.SanitizeSettings(settings, includeWindowTitles: false);
        IReadOnlyList<DiagnosticsTabEntry> cleanTabs = DiagnosticsRedactor.SanitizeGroups([group], includeWindowTitles: false)[0].Tabs;

        Assert.DoesNotContain("Salary", cleanSettings.AutoGroupingRules![0].ToString());
        Assert.DoesNotContain("Salary", cleanTabs[0].ToString());
        Assert.Null(cleanTabs[1].AutoGroupedRuleName);
    }

    [Fact]
    public void AppSettings_UpdatePolicyDefaultsToManual_AndClampsInvalidValue()
    {
        Assert.Equal(2, AppSettings.CurrentVersion);
        Assert.Equal(UpdateCheckPolicy.Manual, AppSettings.Default.UpdatePolicy);

        AppSettings invalid = AppSettings.Default with { UpdatePolicy = (UpdateCheckPolicy)99 };
        SettingsValidationResult result = AppSettingsValidator.Validate(invalid);

        Assert.Equal(UpdateCheckPolicy.Manual, result.Settings.UpdatePolicy);
        Assert.Single(result.Warnings);
    }

    [Fact]
    public void WorkspaceMatcher_NeverOffersToLaunchApplicationFrameHost()
    {
        WorkspaceDefinition ws = new(
            Guid.NewGuid(),
            "Apps",
            0,
            false,
            null,
            [
                new WorkspaceTabEntry(
                    "ApplicationFrameHost.exe",
                    @"C:\Windows\System32\ApplicationFrameHost.exe",
                    "Calculator",
                    null,
                    null,
                    false,
                    new PixelRect(0, 0, 400, 500))
            ]);

        WorkspaceRestorePlan plan = WorkspaceMatcher.PlanRestore(
            ws,
            [],
            ProcessExclusionMatcher.DefaultExcludedProcesses,
            _ => true);

        WorkspaceRestoreEntryPlan entry = Assert.Single(plan.Entries);
        Assert.Equal(WorkspaceRestoreEntryStatus.MissingUnavailable, entry.Status);
        Assert.False(entry.DefaultCheckedToLaunch);
        Assert.Contains("UWP", entry.Reason, StringComparison.OrdinalIgnoreCase);
    }
}
