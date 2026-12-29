using System.Globalization;
using WindowsTabber.Core;

namespace WindowsTabber.Agent;

internal sealed record AgentOptions(
    InactiveWindowMode InactiveMode,
    bool InactiveModeSpecified,
    BackdropTier BackdropTier,
    bool BackdropTierSpecified,
    int StripGapDips,
    bool StripGapSpecified,
    bool DemoMode,
    bool NoTray,
    bool NoHotkeys,
    IReadOnlyList<nint> AttachHwnds,
    string? JournalPath,
    string? SettingsPath,
    string? ReadyFilePath,
    int ExitAfterMs)
{
    public static AgentOptions Parse(string[] args)
    {
        InactiveWindowMode mode = InactiveWindowMode.AlwaysMinimized;
        BackdropTier backdrop = BackdropTier.SystemTransient;
        int stripGap = 0;
        bool modeSpec = false, backdropSpec = false, gapSpec = false;
        bool demo = false, noTray = false, noHotkeys = false;
        List<nint> hwnds = [];
        string? journalPath = null, settingsPath = null, readyFile = null;
        int exitAfterMs = 0;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--inactive-mode" && i + 1 < args.Length) { mode = ParseMode(args[++i]); modeSpec = true; }
            else if (arg == "--backdrop" && i + 1 < args.Length) { backdrop = ParseBackdrop(args[++i]); backdropSpec = true; }
            else if (arg == "--strip-gap" && i + 1 < args.Length && int.TryParse(args[++i], CultureInfo.InvariantCulture, out int gap)) { stripGap = Math.Clamp(gap, 0, StripGeometry.MaxStripGapDips); gapSpec = true; }
            else if (arg == "--demo") { demo = true; }
            else if (arg == "--no-tray") { noTray = true; }
            else if (arg == "--no-hotkeys") { noHotkeys = true; }
            else if (arg == "--attach-hwnds" && i + 1 < args.Length) { ParseHwnds(args[++i], hwnds); }
            else if (arg == "--journal-path" && i + 1 < args.Length) { journalPath = args[++i]; }
            else if (arg == "--settings-path" && i + 1 < args.Length) { settingsPath = args[++i]; }
            else if (arg == "--ready-file" && i + 1 < args.Length) { readyFile = args[++i]; }
            else if (arg == "--exit-after-ms" && i + 1 < args.Length && int.TryParse(args[++i], CultureInfo.InvariantCulture, out int ms)) { exitAfterMs = ms; }
        }

        return new AgentOptions(mode, modeSpec, backdrop, backdropSpec, stripGap, gapSpec, demo, noTray, noHotkeys, hwnds, journalPath, settingsPath, readyFile, exitAfterMs);
    }

    public AppSettings MergeWith(AppSettings loaded) => loaded with
    {
        InactiveMode = InactiveModeSpecified ? InactiveMode : loaded.InactiveMode,
        BackdropTier = BackdropTierSpecified ? BackdropTier : loaded.BackdropTier,
        StripGapDips = StripGapSpecified ? StripGapDips : loaded.StripGapDips
    };

    private static InactiveWindowMode ParseMode(string value) =>
        value.ToUpperInvariant() switch
        {
            "A" => InactiveWindowMode.Stacked,
            "B" => InactiveWindowMode.StackedMinimizeOnDrag,
            _ => InactiveWindowMode.AlwaysMinimized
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
