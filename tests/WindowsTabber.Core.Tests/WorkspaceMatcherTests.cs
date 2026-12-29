using WindowsTabber.Core;
using Xunit;

namespace WindowsTabber.Core.Tests;

public sealed class WorkspaceMatcherTests
{
    private static readonly PixelRect Rect = new(100, 100, 900, 700);

    [Fact]
    public void PlanRestore_PrefersExactThenSubstring_DoesNotHijackUnrelatedWindowForHintedEntry()
    {
        string existingExe = Environment.ProcessPath!;
        WorkspaceDefinition workspace = new(
            Guid.NewGuid(),
            "Dev Stack",
            ActiveIndex: 1,
            IsGroupMaximized: false,
            SavedRestoreRect: null,
            Entries:
            [
                new WorkspaceTabEntry("app.exe", existingExe, "Alpha Report", "Alpha", "#2563EB", IsPinned: true),
                new WorkspaceTabEntry("app.exe", existingExe, "Beta Report", null, null, IsPinned: false),
                new WorkspaceTabEntry("app.exe", existingExe, "Gamma Report", null, null, IsPinned: false),
                new WorkspaceTabEntry("app.exe", existingExe, null, null, null, IsPinned: false),
                new WorkspaceTabEntry("ghost.exe", @"C:\does-not-exist\ghost.exe", "Ghost", null, null, IsPinned: false),
                new WorkspaceTabEntry("notepad.exe", existingExe, "Notes", null, null, IsPinned: false)
            ]);

        OpenWindowSnapshot[] open =
        [
            new(new(0x1, 10, 100), "app.exe", existingExe, "Other App Window", Rect),
            new(new(0x2, 11, 101), "app.exe", existingExe, "Alpha Report", Rect),
            new(new(0x3, 12, 102), "app.exe", existingExe, "My Beta Report Draft", Rect)
        ];

        WorkspaceRestorePlan plan = WorkspaceMatcher.PlanRestore(
            workspace, open, ProcessExclusionMatcher.DefaultExcludedProcesses, File.Exists);

        Assert.Equal(WorkspaceRestoreEntryStatus.MatchedOpen, plan.Entries[0].Status);
        Assert.Equal(0x2, plan.Entries[0].MatchedWindow!.Identity.Hwnd);

        Assert.Equal(WorkspaceRestoreEntryStatus.MatchedOpen, plan.Entries[1].Status);
        Assert.Equal(0x3, plan.Entries[1].MatchedWindow!.Identity.Hwnd);

        // Hinted entry with no title match must stay MissingLaunchable rather than hijacking an unrelated window.
        Assert.Equal(WorkspaceRestoreEntryStatus.MissingLaunchable, plan.Entries[2].Status);
        Assert.Null(plan.Entries[2].MatchedWindow);

        // Unhinted entry falls back to an unclaimed window of the same executable.
        Assert.Equal(WorkspaceRestoreEntryStatus.MatchedOpen, plan.Entries[3].Status);
        Assert.Equal(0x1, plan.Entries[3].MatchedWindow!.Identity.Hwnd);

        Assert.Equal(WorkspaceRestoreEntryStatus.MissingUnavailable, plan.Entries[4].Status);
        Assert.False(plan.Entries[4].DefaultCheckedToLaunch);

        Assert.Equal(WorkspaceRestoreEntryStatus.MissingUnavailable, plan.Entries[5].Status);
        Assert.False(plan.Entries[5].DefaultCheckedToLaunch);
    }

    [Fact]
    public void PlanRestore_MissingExistingExecutable_IsLaunchableAndCheckedByDefault()
    {
        string existingExe = Environment.ProcessPath!;
        WorkspaceDefinition workspace = new(
            Guid.NewGuid(),
            "Single Launch",
            ActiveIndex: 0,
            IsGroupMaximized: false,
            SavedRestoreRect: null,
            Entries:
            [
                new WorkspaceTabEntry("fixture.exe", existingExe, "Doc One", null, null, IsPinned: false)
            ]);

        WorkspaceRestorePlan plan = WorkspaceMatcher.PlanRestore(
            workspace, [], ProcessExclusionMatcher.DefaultExcludedProcesses, File.Exists);

        WorkspaceRestoreEntryPlan entry = Assert.Single(plan.Entries);
        Assert.Equal(WorkspaceRestoreEntryStatus.MissingLaunchable, entry.Status);
        Assert.True(entry.DefaultCheckedToLaunch);
    }

    [Fact]
    public void WorkspaceValidator_WhitespaceProcessName_FallsBackToExecutableFileName()
    {
        WorkspaceDocument doc = new(
            WorkspaceDocument.CurrentVersion,
            [
                new WorkspaceDefinition(
                    Guid.NewGuid(),
                    "Fallback Test",
                    0,
                    false,
                    null,
                    [new WorkspaceTabEntry("   ", @"C:\Apps\MyTool.exe", "Main", null, null, false)])
            ]);

        WorkspaceDocument normalized = WorkspaceValidator.Normalize(doc);

        WorkspaceTabEntry entry = Assert.Single(Assert.Single(normalized.Workspaces).Entries);
        Assert.Equal("mytool.exe", entry.ProcessName);
    }
}
