namespace WindowsTabber.Core;

/// <summary>
/// Pure matcher for opt-in auto-grouping rules. Excluded processes and disabled rules never match.
/// </summary>
public static class AutoGroupingMatcher
{
    public static AutoGroupingRule? MatchWindow(
        bool enabled,
        IReadOnlyList<AutoGroupingRule>? rules,
        string? processNameOrPath,
        string? windowTitle,
        IReadOnlyList<string> excludedProcesses)
    {
        if (!enabled || rules is null || rules.Count == 0)
        {
            return null;
        }

        if (ProcessExclusionMatcher.IsExcluded(processNameOrPath, excludedProcesses))
        {
            return null;
        }

        for (int i = 0; i < rules.Count; i++)
        {
            if (DoesMatchRule(rules[i], processNameOrPath, windowTitle))
            {
                return rules[i];
            }
        }

        return null;
    }

    public static bool DoesMatchRule(AutoGroupingRule rule, string? processNameOrPath, string? windowTitle)
    {
        if (!rule.Enabled)
        {
            return false;
        }

        string? ruleProc = ProcessExclusionMatcher.NormalizeEntry(rule.ProcessName);
        string? ruleTitle = string.IsNullOrWhiteSpace(rule.TitleContains) ? null : rule.TitleContains.Trim();
        if (ruleProc is null && ruleTitle is null)
        {
            return false;
        }

        if (ruleProc is not null)
        {
            string? windowProc = ProcessExclusionMatcher.NormalizeEntry(processNameOrPath);
            if (!string.Equals(ruleProc, windowProc, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (ruleTitle is not null)
        {
            if (string.IsNullOrEmpty(windowTitle)
                || !windowTitle.Contains(ruleTitle, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }
}
