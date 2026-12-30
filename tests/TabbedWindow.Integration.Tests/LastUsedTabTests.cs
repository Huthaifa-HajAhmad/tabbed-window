using TabbedWindow.Agent;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;
using Xunit;
using static TabbedWindow.Integration.Tests.Phase2IpcAndRulesTests;

namespace TabbedWindow.Integration.Tests;

/// <summary>Checks features that must follow the tab or group that the user works with.</summary>
[Collection("Desktop")]
public sealed class LastUsedTabTests
{
    [Fact]
    public void BlendedStrip_NeverShowsTheColorOfThePreviousTab()
    {
        using LaunchedFixture first = TestProcessPaths.LaunchFixture("Blend One", 220, 240, 700, 320, titleBarHex: "0B5C2E");
        using LaunchedFixture second = TestProcessPaths.LaunchFixture("Blend Two", 220, 240, 700, 320, titleBarHex: "F4E3C1");
        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, Path.Combine(first.TempDir, "journal.json"),
                visualOptions: StripVisualOptions.Default with { TabStyle = TabStripStyle.Blended });
            host.AttachPair(first.Hwnd, second.Hwnd);
            NativeStripWindow strip = Assert.IsType<NativeStripWindow>(host.Strips.Values.Single());
            Assert.True(PumpUntil(host, () => strip.TitleBarColor is not null), "The first color was not read.");
            TabGroup group = host.State.Groups.Single();
            RgbColor? firstColor = strip.TitleBarColor;

            WindowIdentity next = group.Members.Single(m => m.Identity != group.ActiveWindow).Identity;
            host.RequestSwitch(group.Id, next);
            Assert.True(PumpUntil(host, () => host.State.Groups.Single().ActiveWindow == next), "The tab did not change.");
            Assert.NotEqual(firstColor, strip.TitleBarColor);
            TestProcessPaths.RaiseAboveOtherApps(next.Hwnd); // Another app can cover it, because Windows may not let a test bring it to the front.
            Assert.True(PumpUntil(host, () => strip.TitleBarColor is not null), "The second color was not read.");
            Assert.NotEqual(firstColor, strip.TitleBarColor);
        });
    }

    [Theory]
    [InlineData(new uint[] { 0xFF112233, 0x00112233, 0xFFAABBCC }, 0x11, 0x22, 0x33)] // The first byte is not part of the color.
    [InlineData(new uint[] { 1, 0xAABBCC, 2, 0xAABBCC, 3 }, 0xAA, 0xBB, 0xCC)]
    [InlineData(new uint[] { 0xFFFFFF }, 0xFF, 0xFF, 0xFF)]
    public void TitleBarColor_IsTheMostCommonPixel(uint[] pixels, byte r, byte g, byte b) =>
        Assert.Equal(new RgbColor(r, g, b), TitleBarColorReader.FindMostCommon(pixels));

    [Fact]
    public void SavingAWorkspaceWithoutAGroupId_SavesTheGroupUsedLast()
    {
        using LaunchedFixture a1 = TestProcessPaths.LaunchFixture("Used A1", 200, 220, 480, 300);
        using LaunchedFixture a2 = TestProcessPaths.LaunchFixture("Used A2", 200, 220, 480, 300);
        using LaunchedFixture b1 = TestProcessPaths.LaunchFixture("Used B1", 720, 220, 480, 300);
        using LaunchedFixture b2 = TestProcessPaths.LaunchFixture("Used B2", 720, 220, 480, 300);
        string pipeName = $"wt-test-used-{Guid.NewGuid():N}";
        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, Path.Combine(a1.TempDir, "journal.json"));
            using AgentRuntimeController runtime = new(host, new SettingsStore(Path.Combine(a1.TempDir, "s.json")), AppSettings.Default, [],
                enableTray: false, enableHotkeys: false, requestExit: () => { }, pipeName: pipeName, workspacesPath: Path.Combine(a1.TempDir, "w.json"));
            host.AttachPair(a1.Hwnd, a2.Hwnd);
            host.AttachPair(b1.Hwnd, b2.Hwnd);
            Pump(host, runtime, 300);

            Assert.All(SaveAfterSwitch(host, runtime, pipeName, 1), title => Assert.StartsWith("Used B", title));
            Assert.All(SaveAfterSwitch(host, runtime, pipeName, 0), title => Assert.StartsWith("Used A", title));
        });
    }

    // Switches to the other tab of one group, as a click on that tab does, and returns the titles that were saved.
    private static List<string?> SaveAfterSwitch(AgentHost host, AgentRuntimeController runtime, string pipeName, int groupIndex)
    {
        TabGroup group = host.State.Groups[groupIndex];
        WindowIdentity target = group.Members.Single(m => m.Identity != group.ActiveWindow).Identity;
        host.RequestSwitch(group.Id, target);
        Pump(host, runtime, 200);
        IpcResponse reply = WaitForIpc(host, runtime, () => new AgentIpcClient(pipeName).SendAsync(new IpcRequest(IpcActions.SaveActiveWorkspace, Name: $"Group {groupIndex}")));
        Assert.True(reply.Ok, reply.Error);
        return [.. reply.Workspaces!.Workspaces.Single(w => w.Name == $"Group {groupIndex}").Entries.Select(e => e.TitleHint)];
    }

    private static bool PumpUntil(AgentHost host, Func<bool> condition, int timeoutMs = 4000)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        while (!condition() && Environment.TickCount64 < deadline) { Pump(host, null, 10); }
        return condition();
    }
}
