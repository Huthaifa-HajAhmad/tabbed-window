using System.ComponentModel;
using System.Net;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using Xunit;

namespace TabbedWindow.Integration.Tests;

/// <summary>Checks that an update starts only after its signature was accepted. No test starts a real installer.</summary>
public sealed class UpdateInstallerTests
{
    private const string InstallerUrl = "https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/download/v9.0.0/setup.exe";
    private static readonly UpdateCheckResult s_update = new(true, true, "1.0.0", "9.0.0", InstallerUrl, new string('a', 64), null, null);

    [Theory]
    [InlineData(null, true, false)] // This build does not know which publisher to trust.
    [InlineData("Publisher", false, false)] // A portable copy has no installer that could replace it.
    [InlineData("Publisher", true, true)]
    public void CanInstall_NeedsATrustedPublisherAndAnInstalledCopy(string? publisher, bool isInstalled, bool expected)
    {
        using Phase4SettingsTests.TempFolder app = new();
        if (isInstalled) { File.WriteAllText(app.File("unins000.exe"), string.Empty); }

        Assert.Equal(expected, UpdateInstaller.CanInstall(publisher, Path.GetDirectoryName(app.File("x"))!));
    }

    [Fact]
    public async Task AcceptedInstaller_IsStarted()
    {
        using Phase4SettingsTests.TempFolder temp = new();
        List<string> started = [];

        string? error = await Create(temp, isTrusted: true, started).DownloadAndStartAsync(s_update);

        Assert.Null(error);
        Assert.Equal("installer", File.ReadAllText(Assert.Single(started)));
    }

    [Fact]
    public async Task RejectedInstaller_IsDeletedAndNeverStarted()
    {
        using Phase4SettingsTests.TempFolder temp = new();
        List<string> started = [];

        string? error = await Create(temp, isTrusted: false, started).DownloadAndStartAsync(s_update);

        Assert.Equal("Not signed.", error);
        Assert.Empty(started);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(temp.File("x"))!, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("https://example.com/setup.exe", "9.0.0")]
    [InlineData(InstallerUrl, "..\\..\\evil")]
    [InlineData(InstallerUrl, "9.0.0+\\..\\..\\evil")]
    [InlineData(InstallerUrl, "9.0.0-a/../../evil")]
    public async Task UnexpectedAddressOrVersion_IsRefused(string url, string version)
    {
        using Phase4SettingsTests.TempFolder temp = new();
        List<string> started = [];

        string? error = await Create(temp, isTrusted: true, started).DownloadAndStartAsync(s_update with { InstallerUrl = url, LatestVersion = version });

        Assert.NotNull(error);
        Assert.Empty(started);
    }

    [Fact]
    public async Task InstallerThatWindowsRefusesToStart_GivesAReason()
    {
        using Phase4SettingsTests.TempFolder temp = new();
        UpdateInstaller installer = new(Path.GetDirectoryName(temp.File("x"))!, new StubVerifier(true), new StubHandler(), _ => throw new Win32Exception(5, "Access is denied."));

        Assert.Contains("Access is denied.", await installer.DownloadAndStartAsync(s_update), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void WithoutATrustedPublisher_ThereIsNoInstaller(string? publisher) =>
        Assert.ThrowsAny<ArgumentException>(() => new UpdateInstaller(publisher!));

    private static UpdateInstaller Create(Phase4SettingsTests.TempFolder temp, bool isTrusted, List<string> started) =>
        new(Path.GetDirectoryName(temp.File("x"))!, new StubVerifier(isTrusted), new StubHandler(), started.Add);

    private sealed class StubVerifier(bool isTrusted) : IUpdatePayloadVerifier
    {
        public PayloadVerificationResult VerifyFile(string filePath, string expectedSha256Hex) => isTrusted ? new(true, null) : new(false, "Not signed.");
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("installer") });
    }
}
