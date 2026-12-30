namespace TabbedWindow.Core;

public static class Plural
{
    /// <summary>Returns text such as "1 group" or "3 groups". Works for words that only add an "s".</summary>
    public static string Of(int count, string singular) => count == 1 ? $"1 {singular}" : $"{count} {singular}s";
}
