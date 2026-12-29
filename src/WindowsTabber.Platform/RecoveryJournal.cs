using System.Text.Json;
using System.Text.Json.Serialization;
using WindowsTabber.Core;

namespace WindowsTabber.Platform;

public sealed record JournalMemberEntry(
    long Hwnd,
    uint Pid,
    long ProcessStartTicksUtc,
    int Left,
    int Top,
    int Right,
    int Bottom,
    bool IsActive,
    bool IsPinned = false,
    string? CustomTitle = null,
    string? AccentColorHex = null,
    Guid? AutoGroupedRuleId = null,
    string? AutoGroupedRuleName = null)
{
    public WindowIdentity ToIdentity() => new((nint)Hwnd, Pid, ProcessStartTicksUtc);
    public PixelRect ToBounds() => new(Left, Top, Right, Bottom);
}

public sealed record JournalGroupEntry(
    Guid GroupId,
    bool IsGroupMaximized,
    int? RestoreLeft,
    int? RestoreTop,
    int? RestoreRight,
    int? RestoreBottom,
    IReadOnlyList<JournalMemberEntry> Members);

public sealed record JournalDocument(int Version, IReadOnlyList<JournalGroupEntry> Groups);

[JsonSerializable(typeof(JournalDocument))]
internal sealed partial class JournalJsonContext : JsonSerializerContext;

/// <summary>
/// Atomic write-ahead crash-recovery journal storing active groups and full window identities.
/// Uses a temp file plus File.Move overwrite so a crash mid-write never corrupts saved state.
/// </summary>
public sealed class RecoveryJournal
{
    public const int CurrentVersion = 1;
    private readonly string _filePath;

    public RecoveryJournal(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WindowsTabber",
            "journal.json");
    }

    public string FilePath => _filePath;

    public void Save(IReadOnlyList<TabGroup> groups)
    {
        string? directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        List<JournalGroupEntry> groupEntries = new(groups.Count);
        foreach (TabGroup group in groups)
        {
            List<JournalMemberEntry> members = new(group.Members.Count);
            foreach (TabMember member in group.Members)
            {
                members.Add(new JournalMemberEntry(
                    member.Identity.Hwnd,
                    member.Identity.Pid,
                    member.Identity.ProcessStartTicksUtc,
                    member.Bounds.Left,
                    member.Bounds.Top,
                    member.Bounds.Right,
                    member.Bounds.Bottom,
                    member.Identity == group.ActiveWindow,
                    member.IsPinned,
                    member.CustomTitle,
                    member.AccentColorHex,
                    member.AutoGroupedRuleId,
                    member.AutoGroupedRuleName));
            }

            PixelRect? restore = group.SavedRestoreRect;
            groupEntries.Add(new JournalGroupEntry(
                group.Id,
                group.DisplayMode == GroupDisplayMode.GroupMaximized,
                restore?.Left,
                restore?.Top,
                restore?.Right,
                restore?.Bottom,
                members));
        }

        JournalDocument document = new(CurrentVersion, groupEntries);
        string json = JsonSerializer.Serialize(document, JournalJsonContext.Default.JournalDocument);
        string tempPath = _filePath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _filePath, overwrite: true);
    }

    public JournalDocument? TryLoad()
    {
        if (!File.Exists(_filePath))
        {
            return null;
        }

        try
        {
            string json = File.ReadAllText(_filePath);
            JournalDocument? doc = JsonSerializer.Deserialize(json, JournalJsonContext.Default.JournalDocument);
            return doc is { Version: CurrentVersion } ? doc : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Clear()
    {
        if (File.Exists(_filePath))
        {
            File.Delete(_filePath);
        }
    }

    public static IReadOnlyList<JournalGroupEntry> ReconcileLiveGroups(
        JournalDocument document,
        Func<nint, WindowIdentity?> inspectIdentity)
    {
        List<JournalGroupEntry> liveGroups = [];
        foreach (JournalGroupEntry group in document.Groups)
        {
            List<JournalMemberEntry> validMembers = [];
            foreach (JournalMemberEntry entry in group.Members)
            {
                WindowIdentity expected = entry.ToIdentity();
                WindowIdentity? live = inspectIdentity(expected.Hwnd);
                if (live == expected)
                {
                    validMembers.Add(entry);
                }
            }

            if (validMembers.Count >= 2)
            {
                liveGroups.Add(group with { Members = validMembers });
            }
        }

        return liveGroups;
    }
}
