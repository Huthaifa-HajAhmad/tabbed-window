using WindowsTabber.Core;
using WindowsTabber.Platform;

namespace WindowsTabber.Agent;

/// <summary>
/// Evaluates opt-in auto-grouping rules (off by default) for newly shown or foregrounded windows.
/// Tracks user-suppressed windows so detached, undone, or ungrouped tabs are never recaptured.
/// </summary>
internal sealed class AutoGroupingCoordinator
{
    private readonly uint _ownPid;
    private readonly Func<AppState> _getState;
    private readonly Func<IReadOnlyList<string>> _getExcluded;
    private readonly Func<bool> _isPaused;
    private readonly Func<nint, bool> _isOnCurrentDesktop;
    private readonly HashSet<WindowIdentity> _suppressed = [];

    private bool _enabled;
    private IReadOnlyList<AutoGroupingRule> _rules = [];

    public bool IsEnabled => _enabled;
    public IReadOnlyList<AutoGroupingRule> Rules => _rules;

    public AutoGroupingCoordinator(
        uint ownPid,
        Func<AppState> getState,
        Func<IReadOnlyList<string>> getExcluded,
        Func<bool> isPaused,
        Func<nint, bool> isOnCurrentDesktop)
    {
        _ownPid = ownPid;
        _getState = getState;
        _getExcluded = getExcluded;
        _isPaused = isPaused;
        _isOnCurrentDesktop = isOnCurrentDesktop;
    }

    public void UpdateConfig(bool enabled, IReadOnlyList<AutoGroupingRule>? rules)
    {
        _enabled = enabled;
        _rules = rules ?? [];
    }

    public void SuppressWindow(WindowIdentity id)
    {
        if (id.IsValid) { _suppressed.Add(id); }
    }

    public void SuppressGroup(TabGroup group)
    {
        for (int i = 0; i < group.Members.Count; i++)
        {
            SuppressWindow(group.Members[i].Identity);
        }
    }

    public void PruneWindow(nint hwnd) => _suppressed.RemoveWhere(id => id.Hwnd == hwnd);

    public (nint AnchorHwnd, Guid RuleId, string RuleName)? FindMatch(nint hwnd, WindowIdentity id)
    {
        if (!_enabled || _rules.Count == 0 || _isPaused() || _suppressed.Contains(id)) { return null; }
        AppState state = _getState();
        if (state.FindGroupByWindow(id) is not null || !_isOnCurrentDesktop(hwnd)) { return null; }

        IReadOnlyList<string> excluded = _getExcluded();
        WindowEligibilityResult elig = WindowEligibilityInspector.EvaluateEligibility(hwnd, _ownPid, excluded);
        if (!elig.IsEligible) { return null; }

        string title = WindowInspector.GetWindowTitle(hwnd);
        AutoGroupingRule? rule = AutoGroupingMatcher.MatchWindow(_enabled, _rules, elig.ProcessName, title, excluded);
        if (rule is null) { return null; }

        nint existingAnchor = FindMatchingGroupAnchor(state, rule, excluded);
        if (existingAnchor != 0 && existingAnchor != hwnd)
        {
            return (existingAnchor, rule.Id, rule.Name);
        }

        nint peerAnchor = FindMatchingUngroupedPeer(state, hwnd, rule, excluded);
        return peerAnchor != 0 ? (peerAnchor, rule.Id, rule.Name) : null;
    }

    private nint FindMatchingGroupAnchor(AppState state, AutoGroupingRule rule, IReadOnlyList<string> excluded)
    {
        for (int g = 0; g < state.Groups.Count; g++)
        {
            TabGroup group = state.Groups[g];
            if (group.IsDesktopHidden || !_isOnCurrentDesktop(group.ActiveWindow.Hwnd)) { continue; }
            for (int m = 0; m < group.Members.Count; m++)
            {
                TabMember member = group.Members[m];
                if (member.AutoGroupedRuleId == rule.Id) { return group.ActiveWindow.Hwnd; }
                string? proc = WindowEligibilityInspector.TryGetProcessName(member.Identity.Hwnd);
                if (!ProcessExclusionMatcher.IsExcluded(proc, excluded)
                    && AutoGroupingMatcher.DoesMatchRule(rule, proc, member.Title))
                {
                    return group.ActiveWindow.Hwnd;
                }
            }
        }

        return 0;
    }

    private nint FindMatchingUngroupedPeer(AppState state, nint excludeHwnd, AutoGroupingRule rule, IReadOnlyList<string> excluded)
    {
        List<GroupableWindowInfo> open = WindowDropScanner.EnumerateGroupableWindows(excludeHwnd, _ownPid, excluded, _isOnCurrentDesktop);
        for (int i = 0; i < open.Count; i++)
        {
            GroupableWindowInfo c = open[i];
            if (_suppressed.Contains(c.Identity) || state.FindGroupByWindow(c.Identity) is not null) { continue; }
            if (AutoGroupingMatcher.DoesMatchRule(rule, c.ProcessName, c.Title))
            {
                return c.Identity.Hwnd;
            }
        }

        return 0;
    }
}
