using System.Globalization;
using WindowsTabber.Core;

namespace WindowsTabber.Agent;

internal sealed record AgentOptions(
    InactiveWindowMode InactiveMode,
    BackdropTier BackdropTier,
    bool DemoMode,
    IReadOnlyList<nint> AttachHwnds,
    string? JournalPath,
    string? ReadyFilePath,
    int ExitAfterMs)
{
    public static AgentOptions Parse(string[] args)
    {
        InactiveWindowMode mode = InactiveWindowMode.Stacked;
        BackdropTier backdrop = BackdropTier.SystemTransient;
        bool demo = false;
        List<nint> hwnds = [];
        string? journalPath = null;
        string? readyFile = null;
        int exitAfterMs = 0;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--inactive-mode" && i + 1 < args.Length) { mode = ParseMode(args[++i]); }
            else if (arg == "--backdrop" && i + 1 < args.Length) { backdrop = ParseBackdrop(args[++i]); }
            else if (arg == "--demo") { demo = true; }
            else if (arg == "--attach-hwnds" && i + 1 < args.Length) { ParseHwnds(args[++i], hwnds); }
            else if (arg == "--journal-path" && i + 1 < args.Length) { journalPath = args[++i]; }
            else if (arg == "--ready-file" && i + 1 < args.Length) { readyFile = args[++i]; }
            else if (arg == "--exit-after-ms" && i + 1 < args.Length && int.TryParse(args[++i], CultureInfo.InvariantCulture, out int ms)) { exitAfterMs = ms; }
        }

        return new AgentOptions(mode, backdrop, demo, hwnds, journalPath, readyFile, exitAfterMs);
    }

    private static InactiveWindowMode ParseMode(string value) =>
        value.ToUpperInvariant() switch
        {
            "B" => InactiveWindowMode.StackedMinimizeOnDrag,
            "C" => InactiveWindowMode.AlwaysMinimized,
            _ => InactiveWindowMode.Stacked
        };

    private static BackdropTier ParseBackdrop(string value) =>
        value switch
        {
            "2" => BackdropTier.BlurredWallpaper,
            "3" => BackdropTier.SolidThemed,
            _ => BackdropTier.SystemTransient
        };

    private static void ParseHwnds(string csv, List<nint> target)
    {
        foreach (string part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (long.TryParse(part, CultureInfo.InvariantCulture, out long value) && value != 0)
            {
                target.Add((nint)value);
            }
        }
    }
}
