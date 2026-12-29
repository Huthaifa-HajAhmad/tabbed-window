using WindowsTabber.Core;
using Xunit;

namespace WindowsTabber.Core.Tests;

public sealed class AutoGroupingMatcherTests
{
    private static readonly AutoGroupingRule CodeRule = new(
        Guid.NewGuid(), "VS Code", Enabled: true, ProcessName: "code.exe", TitleContains: null);
    private static readonly AutoGroupingRule DocsRule = new(
        Guid.NewGuid(), "Docs", Enabled: true, ProcessName: null, TitleContains: "Architecture");
    private static readonly AutoGroupingRule CombinedRule = new(
        Guid.NewGuid(), "Edge Spec", Enabled: true, ProcessName: "msedge.exe", TitleContains: "Spec");

    [Fact]
    public void MatchWindow_DisabledFlag_ReturnsNull()
    {
        AutoGroupingRule? match = AutoGroupingMatcher.MatchWindow(
            enabled: false, [CodeRule], "code.exe", "Program.cs", []);

        Assert.Null(match);
    }

    [Fact]
    public void MatchWindow_ExcludedProcess_ReturnsNull()
    {
        AutoGroupingRule rule = new(Guid.NewGuid(), "Notepad", true, "notepad.exe", null);
        AutoGroupingRule? match = AutoGroupingMatcher.MatchWindow(
            enabled: true, [rule], "notepad.exe", "notes.txt", ProcessExclusionMatcher.DefaultExcludedProcesses);

        Assert.Null(match);
    }

    [Fact]
    public void MatchWindow_MatchesProcessTitleAndCombinedAndSkipsDisabledOrBlank()
    {
        AutoGroupingRule disabled = new(Guid.NewGuid(), "Off", false, "code.exe", null);
        AutoGroupingRule blank = new(Guid.NewGuid(), "Blank", true, " ", "");
        AutoGroupingRule[] rules = [disabled, blank, CombinedRule, CodeRule, DocsRule];

        Assert.Equal(CombinedRule, AutoGroupingMatcher.MatchWindow(true, rules, "MSEDGE", "Phase 2 Spec - Edge", []));
        Assert.Equal(CodeRule, AutoGroupingMatcher.MatchWindow(true, rules, @"C:\Apps\Code.exe", "Main.cs", []));
        Assert.Equal(DocsRule, AutoGroupingMatcher.MatchWindow(true, rules, "msedge.exe", "Architecture Notes", []));
        Assert.Null(AutoGroupingMatcher.MatchWindow(true, rules, "msedge.exe", "Home", []));
    }
}
