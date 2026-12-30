namespace TabbedWindow.Core;

public sealed record DiagnosticsExportOptions(bool IncludeWindowTitles = false);

public sealed record MonitorLayoutInfo(
    string DeviceName,
    bool IsPrimary,
    PixelRect Bounds,
    PixelRect WorkArea,
    uint Dpi);

public sealed record DiagnosticsTabEntry(
    long Hwnd,
    string ProcessName,
    string Title,
    bool IsActive,
    bool IsPinned,
    bool IsUnresponsive,
    string? AccentColorHex,
    string? AutoGroupedRuleName);

public sealed record DiagnosticsGroupEntry(
    Guid GroupId,
    GroupDisplayMode DisplayMode,
    IReadOnlyList<DiagnosticsTabEntry> Tabs);

public sealed record DiagnosticsSummary(
    DateTimeOffset GeneratedAtUtc,
    string AppVersion,
    string OsVersion,
    int OsBuild,
    int LogicalProcessors,
    bool IsPaused,
    bool StartWithWindows,
    bool TitlesIncluded,
    IReadOnlyList<MonitorLayoutInfo> Monitors,
    IReadOnlyList<string> Warnings,
    string? LastCrashSummary);

/// <summary>
/// Redacts sensitive personal paths and window titles from diagnostics bundles by default.
/// Window titles are retained only when the user explicitly opts in.
/// </summary>
public static class DiagnosticsRedactor
{
    public const string RedactedPlaceholder = "[redacted]";
    public const string UserProfileToken = "<USERPROFILE>";

    public static string RedactText(string? text, string? userProfilePath)
    {
        if (string.IsNullOrEmpty(text)) { return string.Empty; }
        if (string.IsNullOrWhiteSpace(userProfilePath)) { return text; }

        string trimmed = userProfilePath.TrimEnd('\\', '/');
        if (string.IsNullOrEmpty(trimmed)) { return text; }

        // Redact raw Windows paths, JSON-escaped double-backslash paths, and forward-slash variants.
        string jsonEscaped = trimmed.Replace("\\", "\\\\", StringComparison.Ordinal);
        string forwardSlash = trimmed.Replace('\\', '/');
        string result = text.Replace(jsonEscaped, UserProfileToken, StringComparison.OrdinalIgnoreCase);
        result = result.Replace(trimmed, UserProfileToken, StringComparison.OrdinalIgnoreCase);
        return result.Replace(forwardSlash, UserProfileToken, StringComparison.OrdinalIgnoreCase);
    }

    public static string RedactTitle(string? title, bool includeWindowTitles)
    {
        if (includeWindowTitles) { return title ?? string.Empty; }
        return RedactedPlaceholder;
    }

    public static AppSettings SanitizeSettings(AppSettings settings, bool includeWindowTitles)
    {
        IReadOnlyList<AutoGroupingRule>? rules = settings.AutoGroupingRules;
        if (includeWindowTitles || rules is null || rules.Count == 0)
        {
            return settings;
        }

        List<AutoGroupingRule> sanitized = new(rules.Count);
        for (int i = 0; i < rules.Count; i++)
        {
            AutoGroupingRule r = rules[i];
            string? title = string.IsNullOrWhiteSpace(r.TitleContains) ? null : RedactedPlaceholder;
            // A rule without its own name is named after its title filter, so the name can hold a title too.
            sanitized.Add(r with { Name = RedactedPlaceholder, TitleContains = title });
        }

        return settings with { AutoGroupingRules = sanitized };
    }

    public static IReadOnlyList<DiagnosticsGroupEntry> SanitizeGroups(
        IReadOnlyList<DiagnosticsGroupEntry> groups,
        bool includeWindowTitles)
    {
        if (includeWindowTitles) { return groups; }
        List<DiagnosticsGroupEntry> clean = new(groups.Count);
        for (int g = 0; g < groups.Count; g++)
        {
            DiagnosticsGroupEntry grp = groups[g];
            List<DiagnosticsTabEntry> tabs = new(grp.Tabs.Count);
            for (int t = 0; t < grp.Tabs.Count; t++)
            {
                DiagnosticsTabEntry tab = grp.Tabs[t];
                tabs.Add(tab with { Title = RedactedPlaceholder, AutoGroupedRuleName = tab.AutoGroupedRuleName is null ? null : RedactedPlaceholder });
            }

            clean.Add(grp with { Tabs = tabs });
        }

        return clean;
    }
}
