using WindowsTabber.Core;
using WindowsTabber.Platform;

namespace WindowsTabber.Agent;

/// <summary>
/// Hosts Phase 3 release infrastructure for the agent: local crash logging with best-effort
/// window restoration, redacted diagnostics bundle export, startup registration, and opt-in
/// HTTPS update checks. Keeps <see cref="AgentHost"/> and <see cref="AgentRuntimeController"/> small.
/// </summary>
internal static class AgentReleaseBridge
{
    private const long DailyCheckIntervalMs = 24L * 60 * 60 * 1000;
    private static readonly CrashLogStore s_crashLogs = new();
    private static Func<AppState?>? s_activeStateProvider;
    private static long s_nextDailyCheckTickMs = Environment.TickCount64 + (60 * 1000);
    private static int s_updateCheckInFlight;
    private static string? s_pendingUpdateNotice;
    private static int s_handlersRegistered;

    public static CrashLogStore CrashLogs => s_crashLogs;

    public static void RegisterCrashHandlers(Func<AppState?> activeStateProvider)
    {
        _ = Interlocked.Exchange(ref s_activeStateProvider, activeStateProvider);
        if (Interlocked.Exchange(ref s_handlersRegistered, 1) != 0) { return; }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                HandleCrash(ex, "AppDomain.UnhandledException");
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            try { _ = s_crashLogs.WriteCrashLog(e.Exception, "TaskScheduler.UnobservedTaskException"); }
            catch (IOException) { }
            e.SetObserved();
        };
    }

    public static void ClearActiveStateProvider() =>
        _ = Interlocked.Exchange(ref s_activeStateProvider, null);

    public static void HandleCrash(Exception ex, string context)
    {
        try { _ = s_crashLogs.WriteCrashLog(ex, context); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        // Best-effort restore so users never stay stuck with minimized tabs; keep journal intact for recovery.
        try
        {
            if (Volatile.Read(ref s_activeStateProvider)?.Invoke() is { } state)
            {
                AgentHostHelpers.RestoreAllWindows(new WindowController(), state);
            }
        }
        catch { }
    }

    public static string ExportDiagnostics(
        AgentHost? host,
        AppSettings settings,
        IReadOnlyList<string> warnings,
        DiagnosticsExportOptions options,
        string? outputZipPath = null,
        StartupRegistration? startup = null)
    {
        StartupRegistration reg = startup ?? new StartupRegistration();
        List<DiagnosticsGroupEntry> groups = [];
        if (host is not null)
        {
            for (int g = 0; g < host.State.Groups.Count; g++)
            {
                TabGroup group = host.State.Groups[g];
                List<DiagnosticsTabEntry> tabs = new(group.Members.Count);
                for (int m = 0; m < group.Members.Count; m++)
                {
                    TabMember member = group.Members[m];
                    string title = DiagnosticsRedactor.RedactTitle(member.DisplayTitle, options.IncludeWindowTitles);
                    tabs.Add(new DiagnosticsTabEntry(
                        member.Identity.Hwnd,
                        WindowEligibilityInspector.TryGetProcessName(member.Identity.Hwnd) ?? string.Empty,
                        title,
                        member.Identity == group.ActiveWindow,
                        member.IsPinned,
                        member.IsUnresponsive,
                        member.AccentColorHex,
                        member.AutoGroupedRuleName));
                }

                groups.Add(new DiagnosticsGroupEntry(group.Id, group.DisplayMode, tabs));
            }
        }

        DiagnosticsSummary summary = new(
            DateTimeOffset.UtcNow,
            AppVersionInfo.CurrentVersion,
            Environment.OSVersion.VersionString,
            AppVersionInfo.CurrentOsBuild,
            Environment.ProcessorCount,
            host?.IsPaused ?? false,
            reg.IsEnabled(),
            options.IncludeWindowTitles,
            MonitorLayoutInspector.GetMonitors(),
            warnings,
            s_crashLogs.TryGetLatestSummary());

        return DiagnosticsBundleExporter.Export(
            summary,
            settings,
            groups,
            host?.Journal ?? new RecoveryJournal(),
            s_crashLogs,
            options,
            outputZipPath);
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        using UpdateChecker checker = new();
        return await checker.CheckAsync(AppVersionInfo.CurrentVersion, AppVersionInfo.CurrentOsBuild, ct).ConfigureAwait(false);
    }

    public static void MaybeRunDailyUpdateCheck(AppSettings settings)
    {
        // Zero background network traffic on default Manual or Disabled policy.
        if (settings.UpdatePolicy != UpdateCheckPolicy.AutoDaily) { return; }
        long now = Environment.TickCount64;
        if (now < Interlocked.Read(ref s_nextDailyCheckTickMs)) { return; }
        if (Interlocked.CompareExchange(ref s_updateCheckInFlight, 1, 0) != 0) { return; }
        _ = Interlocked.Exchange(ref s_nextDailyCheckTickMs, now + DailyCheckIntervalMs);

        _ = Task.Run(async () =>
        {
            try
            {
                UpdateCheckResult result = await CheckForUpdatesAsync().ConfigureAwait(false);
                if (result.UpdateAvailable)
                {
                    string notice = result.Message ?? $"Update {result.LatestVersion} available.";
                    _ = Interlocked.Exchange(ref s_pendingUpdateNotice, notice);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException) { }
            finally { Interlocked.Exchange(ref s_updateCheckInFlight, 0); }
        });
    }

    public static string? ConsumePendingUpdateNotice() =>
        Interlocked.Exchange(ref s_pendingUpdateNotice, null);
}
