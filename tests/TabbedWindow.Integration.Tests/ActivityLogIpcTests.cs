using TabbedWindow.Agent;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using Xunit;
using static TabbedWindow.Integration.Tests.Phase2IpcAndRulesTests;

namespace TabbedWindow.Integration.Tests;

[Collection("Desktop")]
public sealed class ActivityLogIpcTests
{
    [Fact]
    public void RunningApp_ReportsItsActivity_WithoutWindowTitles()
    {
        using LaunchedFixture a = TestProcessPaths.LaunchFixture("Salary A", 200, 200, 480, 320);
        using LaunchedFixture b = TestProcessPaths.LaunchFixture("Salary B", 200, 200, 480, 320);
        string pipeName = $"wt-test-log-{Guid.NewGuid():N}";
        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, Path.Combine(a.TempDir, "journal.json"));
            using AgentRuntimeController runtime = new(host, new SettingsStore(Path.Combine(a.TempDir, "s.json")), AppSettings.Default, [],
                enableTray: false, enableHotkeys: false, requestExit: () => { }, pipeName: pipeName, workspacesPath: Path.Combine(a.TempDir, "w.json"));
            IReadOnlyList<ActivityEntry> Read(long afterId) =>
                WaitForIpc(host, runtime, () => new AgentIpcClient(pipeName).SendAsync(new IpcRequest(IpcActions.GetActivity, AfterId: afterId))).Activity!;

            host.AttachPair(a.Hwnd, b.Hwnd);
            host.SetPaused(true);
            IReadOnlyList<ActivityEntry> first = Read(0);
            TabGroup group = host.State.Groups.Single();
            host.DetachTab(group.Id, group.Members[1].Identity);
            IReadOnlyList<ActivityEntry> second = Read(first[^1].Id);

            Assert.Equal([ActivityKind.Started, ActivityKind.GroupCreated, ActivityKind.GroupingPaused], first.Select(e => e.Kind).Take(3));
            Assert.Contains(second, e => e.Kind == ActivityKind.GroupEnded);
            Assert.DoesNotContain(second, e => e.Id <= first[^1].Id);
            Assert.DoesNotContain("Salary", string.Concat(first.Concat(second).Select(e => e.ToString() + e.Describe())));
        });
    }
}
