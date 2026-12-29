namespace WindowsTabber.Core;

/// <summary>
/// Matches process names or full executable paths against the user-overridable exclusion list.
/// Shell and utility apps with native tabs are excluded by default; browsers stay allowed.
/// </summary>
public static class ProcessExclusionMatcher
{
    public static IReadOnlyList<string> DefaultExcludedProcesses { get; } =
    [
        "explorer.exe",
        "WindowsTerminal.exe",
        "Notepad.exe"
    ];

    public static string? NormalizeEntry(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string fileName = ExtractFileName(raw.Trim());
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        string lower = fileName.ToLowerInvariant();
        return lower.EndsWith(".exe", StringComparison.Ordinal) ? lower : lower + ".exe";
    }

    public static bool IsExcluded(string? processNameOrPath, IReadOnlyList<string> excludedProcesses)
    {
        string? normalized = NormalizeEntry(processNameOrPath);
        if (normalized is null || excludedProcesses.Count == 0)
        {
            return false;
        }

        for (int i = 0; i < excludedProcesses.Count; i++)
        {
            string? candidate = NormalizeEntry(excludedProcesses[i]);
            if (candidate is not null && string.Equals(normalized, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string ExtractFileName(string value)
    {
        int slash = Math.Max(value.LastIndexOf('\\'), value.LastIndexOf('/'));
        return slash >= 0 && slash + 1 < value.Length ? value[(slash + 1)..] : value;
    }
}
