using WindowsTabber.Core;
using WindowsTabber.Platform;
using Xunit;

namespace WindowsTabber.Integration.Tests;

public sealed class RecoveryJournalTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"wt-journal-{Guid.NewGuid():N}");

    public RecoveryJournalTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void SaveAndLoad_RoundTripsGroupsAndIdentities()
    {
        string path = Path.Combine(_tempDir, "journal.json");
        RecoveryJournal journal = new(path);
        WindowIdentity a = new(0x111, 10, 100);
        WindowIdentity b = new(0x222, 20, 200);
        PixelRect rect = new(10, 50, 800, 600);
        TabGroup group = new(
            Guid.NewGuid(),
            [new TabMember(a, "A", rect, 96, rect), new TabMember(b, "B", rect, 96, rect)],
            a,
            GroupDisplayMode.GroupMaximized,
            new PixelRect(100, 100, 900, 700));

        journal.Save([group]);
        JournalDocument? loaded = journal.TryLoad();

        Assert.NotNull(loaded);
        JournalGroupEntry entry = Assert.Single(loaded.Groups);
        Assert.Equal(group.Id, entry.GroupId);
        Assert.True(entry.IsGroupMaximized);
        Assert.Equal(2, entry.Members.Count);
        Assert.Equal(a, entry.Members[0].ToIdentity());
        Assert.Equal(b, entry.Members[1].ToIdentity());
    }

    [Fact]
    public void TryLoad_CorruptJson_ReturnsNull()
    {
        string path = Path.Combine(_tempDir, "journal.json");
        File.WriteAllText(path, "{ broken json");
        RecoveryJournal journal = new(path);

        Assert.Null(journal.TryLoad());
    }

    [Fact]
    public void ReconcileLiveGroups_RejectsReusedHwndWithDifferentStartTimeOrPid()
    {
        WindowIdentity a = new(0x111, 10, 100);
        WindowIdentity b = new(0x222, 20, 200);
        WindowIdentity reusedB = new(0x222, 20, 999);
        JournalDocument doc = new(
            RecoveryJournal.CurrentVersion,
            [
                new JournalGroupEntry(
                    Guid.NewGuid(),
                    false,
                    null, null, null, null,
                    [
                        new JournalMemberEntry(a.Hwnd, a.Pid, a.ProcessStartTicksUtc, 0, 0, 100, 100, true),
                        new JournalMemberEntry(b.Hwnd, b.Pid, b.ProcessStartTicksUtc, 0, 0, 100, 100, false)
                    ])
            ]);

        IReadOnlyList<JournalGroupEntry> live = RecoveryJournal.ReconcileLiveGroups(
            doc,
            hwnd => hwnd == a.Hwnd ? a : reusedB);

        Assert.Empty(live);
    }
}
