namespace WindowsTabber.Core;

public sealed record WorkspaceTabEntry(
    string ProcessName,
    string? ExecutablePath,
    string? TitleHint,
    string? CustomTitle,
    string? AccentColorHex,
    bool IsPinned,
    PixelRect? LastBounds = null);

public sealed record WorkspaceDefinition(
    Guid Id,
    string Name,
    int ActiveIndex,
    bool IsGroupMaximized,
    PixelRect? SavedRestoreRect,
    IReadOnlyList<WorkspaceTabEntry> Entries);

public sealed record WorkspaceDocument(
    int Version,
    IReadOnlyList<WorkspaceDefinition> Workspaces)
{
    public const int CurrentVersion = 1;
    public static WorkspaceDocument Empty { get; } = new(CurrentVersion, []);
}

public sealed record OpenWindowSnapshot(
    WindowIdentity Identity,
    string ProcessName,
    string? ExecutablePath,
    string Title,
    PixelRect Bounds);

public enum WorkspaceRestoreEntryStatus
{
    MatchedOpen = 0,
    MissingLaunchable = 1,
    MissingUnavailable = 2
}

public sealed record WorkspaceRestoreEntryPlan(
    int EntryIndex,
    WorkspaceTabEntry Entry,
    WorkspaceRestoreEntryStatus Status,
    OpenWindowSnapshot? MatchedWindow,
    bool DefaultCheckedToLaunch,
    string Reason);

public sealed record WorkspaceRestorePlan(
    Guid WorkspaceId,
    string WorkspaceName,
    IReadOnlyList<WorkspaceRestoreEntryPlan> Entries);

public static class WorkspaceValidator
{
    public static WorkspaceDocument Normalize(WorkspaceDocument? raw)
    {
        if (raw is null || raw.Workspaces is null || raw.Workspaces.Count == 0)
        {
            return WorkspaceDocument.Empty;
        }

        List<WorkspaceDefinition> clean = [];
        HashSet<Guid> seenIds = [];
        for (int i = 0; i < raw.Workspaces.Count; i++)
        {
            WorkspaceDefinition? ws = NormalizeWorkspace(raw.Workspaces[i], seenIds);
            if (ws is not null)
            {
                clean.Add(ws);
            }
        }

        return new WorkspaceDocument(WorkspaceDocument.CurrentVersion, clean);
    }

    private static WorkspaceDefinition? NormalizeWorkspace(WorkspaceDefinition? ws, HashSet<Guid> seenIds)
    {
        if (ws is null || string.IsNullOrWhiteSpace(ws.Name) || ws.Entries is null || ws.Entries.Count == 0)
        {
            return null;
        }

        Guid id = ws.Id == Guid.Empty ? Guid.NewGuid() : ws.Id;
        if (!seenIds.Add(id))
        {
            return null;
        }

        List<WorkspaceTabEntry> entries = [];
        for (int i = 0; i < ws.Entries.Count; i++)
        {
            WorkspaceTabEntry e = ws.Entries[i];
            string? proc = ProcessExclusionMatcher.NormalizeEntry(
                string.IsNullOrWhiteSpace(e.ProcessName) ? e.ExecutablePath : e.ProcessName);
            if (proc is null) { continue; }
            string? custom = string.IsNullOrWhiteSpace(e.CustomTitle) ? null : e.CustomTitle.Trim();
            string? color = TabColorValidator.TryNormalizeHex(e.AccentColorHex, out string? normHex) ? normHex : null;
            string? exe = string.IsNullOrWhiteSpace(e.ExecutablePath) ? null : e.ExecutablePath.Trim();
            string? hint = string.IsNullOrWhiteSpace(e.TitleHint) ? null : e.TitleHint.Trim();
            entries.Add(new WorkspaceTabEntry(proc, exe, hint, custom, color, e.IsPinned, e.LastBounds));
        }

        if (entries.Count == 0) { return null; }
        int active = Math.Clamp(ws.ActiveIndex, 0, entries.Count - 1);
        return new WorkspaceDefinition(id, ws.Name.Trim(), active, ws.IsGroupMaximized, ws.SavedRestoreRect, entries);
    }
}
