using System.ComponentModel;
using System.Diagnostics;
using TabbedWindow.Core;

namespace TabbedWindow.Platform;

/// <summary>
/// Downloads the installer of a new version, checks its hash and signature, and starts it. The installer closes
/// Tabbed Window, replaces its files and starts it again. A file that fails a check is deleted and never started.
/// </summary>
public sealed class UpdateInstaller(string downloadDirectory, IUpdatePayloadVerifier verifier, HttpMessageHandler? handler, Action<string> start)
{
    private const string UninstallerName = "unins000.exe"; // Our installer places this file next to the app.

    /// <summary>Installs only files that are signed by exactly <paramref name="trustedPublisher"/>.</summary>
    public UpdateInstaller(string trustedPublisher) : this(
        Path.Combine(AppVersionInfo.UserDataDirectory, "updates"), new AuthenticodeVerifier(trustedPublisher), handler: null, StartInstaller) =>
        ArgumentException.ThrowIfNullOrWhiteSpace(trustedPublisher); // Without a name, the verifier would accept every publisher.

    /// <summary>True when this build knows which publisher to trust, and this copy came from the installer.</summary>
    public static bool CanInstall(string? trustedPublisher, string appDirectory) =>
        !string.IsNullOrWhiteSpace(trustedPublisher) && File.Exists(Path.Combine(appDirectory, UninstallerName));

    /// <summary>Returns null when the installer has started, or the reason why it did not.</summary>
    public async Task<string?> DownloadAndStartAsync(UpdateCheckResult update, CancellationToken ct = default)
    {
        // The version becomes part of a file name, so it must really be a version.
        if (update.InstallerUrl is not { } url || update.InstallerSha256 is not { } hash || !SemVerComparer.TryCompare(update.LatestVersion, update.CurrentVersion, out int order) || order <= 0)
        {
            return "There is no newer version to install.";
        }

        string file = Path.Combine(downloadDirectory, $"TabbedWindow-{update.LatestVersion}-setup.exe");
        using UpdateChecker downloader = new(verifier: verifier, handler: handler);
        PayloadVerificationResult result = await downloader.DownloadAndVerifyAsync(url, hash, file, ct).ConfigureAwait(false);
        if (!result.IsValid) { return result.Error ?? "The downloaded file could not be checked."; }
        // Windows or a virus scanner can refuse to start the file.
        try { start(file); }
        catch (Win32Exception ex) { return $"Windows did not start the installer: {ex.Message}"; }
        return null;
    }

    private static void StartInstaller(string file)
    {
        // /SILENT shows only a progress window. RELAUNCH is our own option, see installer/TabbedWindow.iss.
        using Process? process = Process.Start(new ProcessStartInfo(file, "/SILENT /SUPPRESSMSGBOXES /NORESTART /RELAUNCH=1") { UseShellExecute = false });
    }
}
