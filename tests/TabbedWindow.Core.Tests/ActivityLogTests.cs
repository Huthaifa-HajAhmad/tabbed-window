using TabbedWindow.Core;
using Xunit;

namespace TabbedWindow.Core.Tests;

public sealed class ActivityLogTests
{
    private static readonly WindowIdentity s_a = new(0x101, 1001, 10), s_b = new(0x102, 1002, 20), s_c = new(0x103, 1003, 30);
    private static readonly PixelRect s_area = new(0, 0, 1920, 1040), s_bounds = new(200, 200, 1000, 800);

    [Fact]
    public void Entry_HasNoFieldThatCouldHoldATitleOrAPath()
    {
        // The app file name is the only text. A new text field must be a deliberate privacy decision.
        IEnumerable<string> textFields = typeof(ActivityEntry).GetProperties().Where(p => p.PropertyType == typeof(string)).Select(p => p.Name);

        Assert.Equal([nameof(ActivityEntry.App)], textFields);
    }

    [Theory]
    [InlineData(@"C:\Users\Alice\secret\tool.exe", "tool.exe")]
    [InlineData("C:/Users/Alice/tool.exe", "tool.exe")]
    [InlineData("tool.exe", "tool.exe")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Add_KeepsOnlyTheFileNameOfAnApp(string? app, string? expected)
    {
        ActivityLog log = new();

        log.Add(ActivityKind.TabAdded, app);

        Assert.Equal(expected, log.ReadAfter(0).Single().App);
    }

    [Fact]
    public void ReadAfter_ReturnsOnlyNewerEntries_AndTheLogDropsTheOldestOnes()
    {
        ActivityLog log = new(capacity: 3);
        for (int i = 1; i <= 5; i++) { log.Add(ActivityKind.GroupCreated, count: i); }

        IReadOnlyList<ActivityEntry> all = log.ReadAfter(0);

        Assert.Equal([3, 4, 5], all.Select(e => e.Count));
        Assert.Equal([5], log.ReadAfter(all[1].Id).Select(e => e.Count));
        Assert.Empty(log.ReadAfter(all[2].Id));
    }

    [Fact]
    public void ANewLog_ContinuesWithHigherIds_SoAReaderNoticesARestart()
    {
        ActivityLog first = new(), second = new(startTime: DateTimeOffset.UtcNow.AddSeconds(1));
        first.Add(ActivityKind.Started);
        second.Add(ActivityKind.Started);

        Assert.Single(second.ReadAfter(first.ReadAfter(0)[^1].Id));
    }

    [Fact]
    public void Changes_FollowAGroupFromStartToEnd()
    {
        AppState empty = AppState.Create();

        (AppState pair, var created) = Step(empty, new GroupWindowsRequested(Member(s_a), Member(s_b)));
        (AppState three, var added) = Step(pair, new GroupWindowsRequested(Member(s_a), Member(s_c)));
        (AppState hung, var stopped) = Step(three, new WindowResponsivenessChanged(s_c, true));
        (AppState moved, var movedChanges) = Step(hung, new WindowBoundsChanged(hung.Groups[0].ActiveWindow, s_bounds with { Left = 210 }, 96, s_area));
        (AppState closed, var gone) = Step(moved, new WindowDestroyed(s_c));
        (_, var ended) = Step(closed, new UngroupAllRequested());

        Assert.Equal([new(ActivityKind.GroupCreated, null, 2)], created);
        Assert.Contains(new(ActivityKind.TabAdded, s_c, 3), added);
        Assert.Equal([new(ActivityKind.StoppedResponding, s_c, null)], stopped);
        Assert.Empty(movedChanges);
        Assert.Contains(new(ActivityKind.WindowClosed, s_c, null), gone);
        Assert.Equal([new(ActivityKind.GroupEnded, null, 2)], ended);
    }

    [Fact]
    public void Changes_NameWhyAWindowJoinedOrLeft()
    {
        AppState pair = Step(AppState.Create(), new GroupWindowsRequested(Member(s_a), Member(s_b))).After;
        (AppState three, var byRule) = Step(pair, new AutoGroupWindowRequested(Member(s_a), Member(s_c), Guid.NewGuid(), "Private rule"));
        (_, var detached) = Step(three, new DetachTabRequested(three.Groups[0].Id, s_c));
        var failed = ActivityChanges.Find(three, three, new TabActivationFailed(three.Groups[0].Id, s_b));

        Assert.Contains(new(ActivityKind.TabAddedByRule, s_c, 3), byRule);
        Assert.Contains(new(ActivityKind.TabRemoved, s_c, 2), detached);
        Assert.Equal([new(ActivityKind.SwitchFailed, s_b, null)], failed);
    }

    [Fact]
    public void Changes_ReportTheTabThatCameToTheFront()
    {
        AppState pair = Step(AppState.Create(), new GroupWindowsRequested(Member(s_a), Member(s_b))).After;
        WindowIdentity other = pair.Groups[0].Members.Single(m => m.Identity != pair.Groups[0].ActiveWindow).Identity;

        Assert.Equal([new(ActivityKind.TabSwitched, other, null)], Step(pair, new WindowActivated(other)).Changes);
    }

    [Fact]
    public void EveryKind_HasItsOwnSentence()
    {
        List<string> sentences = [.. Enum.GetValues<ActivityKind>().Select(k => new ActivityEntry(1, default, k, "a.exe", 2).Describe())];

        Assert.All(sentences, s => Assert.EndsWith(".", s));
        Assert.Equal(sentences.Count, sentences.Distinct().Count());
    }

    [Fact]
    public void SettingsLine_SaysWhatChanged()
    {
        AppSettings before = AppSettings.Default;
        AppSettings after = before with { TabStyle = TabStripStyle.Pill, Look = new TabLook(ColorTheme.Ocean), ExcludedProcesses = ["secret.exe"] };

        SettingsAreas areas = SettingsChanges.Find(before, after);
        string line = new ActivityEntry(1, default, ActivityKind.SettingsChanged, Settings: areas).Describe();

        Assert.Equal("Changed settings: theme, tab style, excluded apps.", line);
    }

    [Fact]
    public void SettingsWithEqualContent_AreNoChange()
    {
        AppSettings settings = AppSettings.Default, copy = settings with { ExcludedProcesses = [.. settings.ExcludedProcesses], AutoGroupingRules = [], Look = new TabLook() };

        Assert.Equal(SettingsAreas.None, SettingsChanges.Find(settings, copy));
    }

    [Fact]
    public void EverySetting_BelongsToAnArea()
    {
        AppSettings s = AppSettings.Default;
        TabLook look = s.Look!;
        List<AppSettings> edits =
        [
            s with { InactiveMode = InactiveWindowMode.Stacked }, s with { BackdropTier = BackdropTier.SystemTransient }, s with { StripGapDips = 5 },
            s with { GroupingModifier = GroupingModifier.Alt }, s with { ExcludedProcesses = [] }, s with { Hotkeys = s.Hotkeys with { NextTab = "Alt+N" } },
            s with { TabStyle = TabStripStyle.Pill }, s with { TintOpacityPercent = 10 }, s with { AccentColorHex = "#112233" }, s with { HoverPreviewsEnabled = false },
            s with { AutoGroupingEnabled = true }, s with { AutoGroupingRules = [new(Guid.NewGuid(), "R", true, "a.exe", null)] }, s with { UpdatePolicy = UpdateCheckPolicy.Disabled },
            s with { Look = look with { Theme = ColorTheme.Rose } }, s with { Look = look with { Mode = ColorMode.Dark } }, s with { Look = look with { CornerRadiusDips = 1 } },
            s with { Look = look with { MaxTabWidthDips = 150 } }, s with { Look = look with { TextSizeDips = 15 } }, s with { Look = look with { ShowIcons = false } },
            s with { Look = look with { CloseButton = CloseButtonVisibility.Always } }, s with { Look = look with { ShowAddButton = false } }
        ];

        Assert.All(edits, edit => Assert.NotEqual(SettingsAreas.None, SettingsChanges.Find(s, edit)));
    }

    private static (AppState After, IReadOnlyList<ActivityChange> Changes) Step(AppState before, WindowEvent evt)
    {
        AppState after = GroupReducer.Reduce(before, evt).State;
        return (after, ActivityChanges.Find(before, after, evt));
    }

    private static TabMember Member(WindowIdentity id) => new(id, "Private title", s_bounds, 96, s_area);
}
