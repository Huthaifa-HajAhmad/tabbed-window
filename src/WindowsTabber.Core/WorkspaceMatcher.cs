namespace WindowsTabber.Core;

/// <summary>
/// Matches saved workspace tabs to currently open windows in priority order:
/// 1) exact process + title, 2) process + title substring, 3) process-only fallback.
/// Each open window is claimed at most once so unrelated windows are never overwritten.
/// </summary>
public static class WorkspaceMatcher
{
    public static WorkspaceRestorePlan PlanRestore(
        WorkspaceDefinition workspace,
        IReadOnlyList<OpenWindowSnapshot> openWindows,
        IReadOnlyList<string> excludedProcesses,
        Func<string, bool> executableExists)
    {
        HashSet<WindowIdentity> used = [];
        OpenWindowSnapshot?[] matched = new OpenWindowSnapshot?[workspace.Entries.Count];

        // Run three priority passes so a weaker earlier entry cannot steal a better later match.
        AssignMatches(workspace.Entries, openWindows, excludedProcesses, used, matched, pass: 1);
        AssignMatches(workspace.Entries, openWindows, excludedProcesses, used, matched, pass: 2);
        AssignMatches(workspace.Entries, openWindows, excludedProcesses, used, matched, pass: 3);

        List<WorkspaceRestoreEntryPlan> plans = new(workspace.Entries.Count);
        for (int i = 0; i < workspace.Entries.Count; i++)
        {
            plans.Add(BuildEntryPlan(i, workspace.Entries[i], matched[i], excludedProcesses, executableExists));
        }

        return new WorkspaceRestorePlan(workspace.Id, workspace.Name, plans);
    }

    private static void AssignMatches(
        IReadOnlyList<WorkspaceTabEntry> entries,
        IReadOnlyList<OpenWindowSnapshot> openWindows,
        IReadOnlyList<string> excludedProcesses,
        HashSet<WindowIdentity> used,
        OpenWindowSnapshot?[] matched,
        int pass)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            if (matched[i] is not null) { continue; }
            WorkspaceTabEntry entry = entries[i];
            if (ProcessExclusionMatcher.IsExcluded(entry.ProcessName, excludedProcesses)) { continue; }

            OpenWindowSnapshot? found = FindCandidate(entry, openWindows, used, pass);
            if (found is not null)
            {
                matched[i] = found;
                used.Add(found.Identity);
            }
        }
    }

    private static OpenWindowSnapshot? FindCandidate(
        WorkspaceTabEntry entry,
        IReadOnlyList<OpenWindowSnapshot> openWindows,
        HashSet<WindowIdentity> used,
        int pass)
    {
        string? wantProc = ProcessExclusionMatcher.NormalizeEntry(entry.ProcessName);
        string? hint = string.IsNullOrWhiteSpace(entry.TitleHint) ? null : entry.TitleHint.Trim();

        for (int i = 0; i < openWindows.Count; i++)
        {
            OpenWindowSnapshot win = openWindows[i];
            if (used.Contains(win.Identity)) { continue; }
            string? winProc = ProcessExclusionMatcher.NormalizeEntry(win.ProcessName);
            if (!string.Equals(wantProc, winProc, StringComparison.OrdinalIgnoreCase)) { continue; }

            if (MatchesPass(hint, win.Title, pass))
            {
                return win;
            }
        }

        return null;
    }

    private static bool MatchesPass(string? hint, string title, int pass) => pass switch
    {
        1 => hint is not null && string.Equals(title, hint, StringComparison.OrdinalIgnoreCase),
        2 => hint is not null && title.Contains(hint, StringComparison.OrdinalIgnoreCase),
        _ => hint is null
    };

    private static WorkspaceRestoreEntryPlan BuildEntryPlan(
        int index,
        WorkspaceTabEntry entry,
        OpenWindowSnapshot? matched,
        IReadOnlyList<string> excludedProcesses,
        Func<string, bool> executableExists)
    {
        if (matched is not null)
        {
            return new WorkspaceRestoreEntryPlan(
                index, entry, WorkspaceRestoreEntryStatus.MatchedOpen, matched, false, "Already open");
        }

        if (ProcessExclusionMatcher.IsExcluded(entry.ProcessName, excludedProcesses))
        {
            return new WorkspaceRestoreEntryPlan(
                index, entry, WorkspaceRestoreEntryStatus.MissingUnavailable, null, false, "Excluded by settings");
        }

        if (string.Equals(ProcessExclusionMatcher.NormalizeEntry(entry.ProcessName), "applicationframehost.exe", StringComparison.OrdinalIgnoreCase))
        {
            return new WorkspaceRestoreEntryPlan(
                index, entry, WorkspaceRestoreEntryStatus.MissingUnavailable, null, false, "UWP / Store app — open manually to reattach");
        }

        if (!string.IsNullOrWhiteSpace(entry.ExecutablePath)
            && entry.ExecutablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && executableExists(entry.ExecutablePath))
        {
            return new WorkspaceRestoreEntryPlan(
                index, entry, WorkspaceRestoreEntryStatus.MissingLaunchable, null, true, "Ready to launch");
        }

        return new WorkspaceRestoreEntryPlan(
            index, entry, WorkspaceRestoreEntryStatus.MissingUnavailable, null, false, "Executable not found");
    }
}
