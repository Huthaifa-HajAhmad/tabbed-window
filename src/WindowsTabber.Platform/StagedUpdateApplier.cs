using System.Diagnostics;
using WindowsTabber.Core;

namespace WindowsTabber.Platform;

public sealed record StagedUpdateResult(bool Succeeded, bool RolledBack, string Message);

/// <summary>
/// Performs side-by-side staged updates with pre-swap and post-swap live IPC health checks.
/// If either probe fails, the previous installation is restored intact with zero partial state.
/// </summary>
public static class StagedUpdateApplier
{
    public const string AgentExecutableName = "WindowsTabber.Agent.exe";

    public static async Task<StagedUpdateResult> ApplyStagedDirectoryAsync(
        string installDir,
        string stagedDir,
        string backupDir,
        Func<string, CancellationToken, Task<bool>>? healthProbe = null,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(installDir)) { return new(false, false, "Current install directory does not exist."); }
        if (!Directory.Exists(stagedDir)) { return new(false, false, "Staged update directory does not exist."); }

        string stagedAgent = Path.Combine(stagedDir, AgentExecutableName);
        if (!File.Exists(stagedAgent)) { return new(false, false, $"Staged directory is missing {AgentExecutableName}."); }

        Func<string, CancellationToken, Task<bool>> probe = healthProbe ?? RunLiveIpcHealthProbeAsync;
        bool preSwapOk = await probe(stagedAgent, ct).ConfigureAwait(false);
        if (!preSwapOk)
        {
            return new(false, false, "Pre-swap health check failed on staged build; current installation was left untouched.");
        }

        if (!SwapDirectories(installDir, stagedDir, backupDir, out string? swapError))
        {
            return new(false, false, swapError ?? "Failed to swap staged directory into install path.");
        }

        string installedAgent = Path.Combine(installDir, AgentExecutableName);
        bool postSwapOk;
        try
        {
            postSwapOk = File.Exists(installedAgent) && await probe(installedAgent, ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            postSwapOk = false;
        }
        if (postSwapOk)
        {
            return new(true, false, "Update applied and passed live IPC health check.");
        }

        bool restored = RollbackDirectories(installDir, backupDir);
        return restored
            ? new(false, true, "Post-swap health check failed; rolled back cleanly to the previous version.")
            : new(false, false, "Post-swap health check failed and rollback could not restore the backup directory.");
    }

    public static async Task<bool> RunLiveIpcHealthProbeAsync(string agentExePath, CancellationToken ct = default)
    {
        if (!File.Exists(agentExePath)) { return false; }
        string tempDir = Path.Combine(Path.GetTempPath(), $"wt-probe-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string pipeName = $"wt-health-{Guid.NewGuid():N}";
        string settingsPath = Path.Combine(tempDir, "settings.json");
        string workspacesPath = Path.Combine(tempDir, "workspaces.json");
        string journalPath = Path.Combine(tempDir, "journal.json");
        Process? proc = null;

        try
        {
            ProcessStartInfo psi = new(agentExePath) { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("--no-tray");
            psi.ArgumentList.Add("--no-hotkeys");
            psi.ArgumentList.Add("--no-single-instance");
            psi.ArgumentList.Add("--pipe-name");
            psi.ArgumentList.Add(pipeName);
            psi.ArgumentList.Add("--settings-path");
            psi.ArgumentList.Add(settingsPath);
            psi.ArgumentList.Add("--workspaces-path");
            psi.ArgumentList.Add(workspacesPath);
            psi.ArgumentList.Add("--journal-path");
            psi.ArgumentList.Add(journalPath);
            psi.ArgumentList.Add("--exit-after-ms");
            psi.ArgumentList.Add("3500");

            proc = Process.Start(psi);
            if (proc is null) { return false; }

            AgentIpcClient client = new(pipeName);
            long deadline = Environment.TickCount64 + 3000;
            bool healthy = false;
            while (Environment.TickCount64 < deadline && !proc.HasExited && !ct.IsCancellationRequested)
            {
                IpcResponse reply = await client.SendAsync(new IpcRequest(IpcActions.HealthCheck), timeoutMs: 500, ct).ConfigureAwait(false);
                if (reply.Ok) { healthy = true; break; }
                await Task.Delay(75, ct).ConfigureAwait(false);
            }

            if (!proc.HasExited)
            {
                if (!proc.WaitForExit(4500)) { proc.Kill(entireProcessTree: true); }
            }

            return healthy && proc.ExitCode == 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            return false;
        }
        finally
        {
            if (proc is not null)
            {
                if (!proc.HasExited) { try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }
                proc.Dispose();
            }

            try { if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); } }
            catch (IOException) { }
        }
    }

    private static bool SwapDirectories(string installDir, string stagedDir, string backupDir, out string? error)
    {
        error = null;
        try
        {
            if (Directory.Exists(backupDir)) { Directory.Delete(backupDir, recursive: true); }
            string? backupParent = Path.GetDirectoryName(backupDir);
            if (!string.IsNullOrEmpty(backupParent)) { Directory.CreateDirectory(backupParent); }
            Directory.Move(installDir, backupDir);
            try
            {
                Directory.Move(stagedDir, installDir);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!Directory.Exists(installDir) && Directory.Exists(backupDir)) { Directory.Move(backupDir, installDir); }
                error = $"Failed moving staged files into place: {ex.Message}";
                return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = $"Failed backing up current install directory: {ex.Message}";
            return false;
        }
    }

    private static bool RollbackDirectories(string installDir, string backupDir)
    {
        try
        {
            if (!Directory.Exists(backupDir)) { return false; }
            string failedDir = $"{installDir}.failed-{Guid.NewGuid():N}";
            if (Directory.Exists(installDir)) { Directory.Move(installDir, failedDir); }
            Directory.Move(backupDir, installDir);
            try { if (Directory.Exists(failedDir)) { Directory.Delete(failedDir, recursive: true); } }
            catch (IOException) { }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
