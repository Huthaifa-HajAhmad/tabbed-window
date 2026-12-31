using System.Globalization;
using TabbedWindow.Core;
using TabbedWindow.Platform;

namespace TabbedWindow.Agent;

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
    int ExitAfterMs,
    string? PipeName = null,
    string? WorkspacesPath = null,
    bool PrintVersion = false,
    bool ExportDiagnostics = false,
    string? DiagnosticsOutputPath = null,
    bool IncludeWindowTitles = false,
    bool CheckUpdates = false,
    bool NoSingleInstance = false,
    bool StartedByWindows = false)
{
    /// <summary>True when a person starts the app normally, and not a script, a test or the demo.</summary>
    public bool IsEverydayLaunch => !DemoMode && !NoTray && AttachHwnds.Count == 0 && ExitAfterMs <= 0;

    public bool PrintsToTerminal => PrintVersion || ExportDiagnostics || CheckUpdates || DemoMode;

    public static AgentOptions Parse(string[] args)
    {
        OptionParser parser = new();
        for (int i = 0; i < args.Length; i++)
        {
            string? next = i + 1 < args.Length ? args[i + 1] : null;
            if (parser.ApplyOption(args[i], next)) { i++; }
        }

        return parser.Build();
    }

    public AppSettings MergeWith(AppSettings loaded) => loaded with
    {
        InactiveMode = InactiveModeSpecified ? InactiveMode : loaded.InactiveMode,
        BackdropTier = BackdropTierSpecified ? BackdropTier : loaded.BackdropTier,
        StripGapDips = StripGapSpecified ? StripGapDips : loaded.StripGapDips
    };

    private sealed class OptionParser
    {
        private InactiveWindowMode _mode = InactiveWindowMode.AlwaysMinimized;
        private BackdropTier _backdrop = BackdropTier.SystemTransient;
        private int _stripGap, _exitAfterMs;
        private bool _modeSpec, _backdropSpec, _gapSpec, _demo, _noTray, _noHotkeys;
        private bool _printVersion, _exportDiag, _includeTitles, _checkUpdates, _noSingleInstance, _startedByWindows;
        private readonly List<nint> _hwnds = [];
        private string? _journalPath, _settingsPath, _readyFile, _pipeName, _workspacesPath, _diagPath;

        public bool ApplyOption(string arg, string? value)
        {
            if (arg == "--export-diagnostics")
            {
                _exportDiag = true;
                if (value is not null && !value.StartsWith("--", StringComparison.Ordinal)) { _diagPath = value; return true; }
                return false;
            }
            if (ApplyFlag(arg)) { return false; }
            return value is not null && ApplyValueOption(arg, value);
        }

        public AgentOptions Build() => new(
            _mode, _modeSpec, _backdrop, _backdropSpec, _stripGap, _gapSpec,
            _demo, _noTray, _noHotkeys, _hwnds, _journalPath, _settingsPath, _readyFile, _exitAfterMs, _pipeName, _workspacesPath,
            _printVersion, _exportDiag, _diagPath, _includeTitles, _checkUpdates, _noSingleInstance, _startedByWindows);

        private bool ApplyFlag(string arg)
        {
            switch (arg)
            {
                case "--demo": _demo = true; return true;
                case "--no-tray": _noTray = true; return true;
                case "--no-hotkeys": _noHotkeys = true; return true;
                case "--version": _printVersion = true; return true;
                case "--include-window-titles": _includeTitles = true; return true;
                case "--check-updates": _checkUpdates = true; return true;
                case "--no-single-instance": _noSingleInstance = true; return true;
                case StartupRegistration.StartupFlag: _startedByWindows = true; return true;
                default: return false;
            }
        }

        private bool ApplyValueOption(string arg, string value)
        {
            switch (arg)
            {
                case "--inactive-mode": _mode = ParseMode(value); _modeSpec = true; return true;
                case "--backdrop": _backdrop = ParseBackdrop(value); _backdropSpec = true; return true;
                case "--strip-gap" when int.TryParse(value, CultureInfo.InvariantCulture, out int gap):
                    _stripGap = Math.Clamp(gap, 0, StripGeometry.MaxStripGapDips); _gapSpec = true; return true;
                case "--attach-hwnds": ParseHwnds(value, _hwnds); return true;
                case "--journal-path": _journalPath = value; return true;
                case "--settings-path": _settingsPath = value; return true;
                case "--workspaces-path": _workspacesPath = value; return true;
                case "--pipe-name": _pipeName = value; return true;
                case "--ready-file": _readyFile = value; return true;
                case "--exit-after-ms" when int.TryParse(value, CultureInfo.InvariantCulture, out int ms):
                    _exitAfterMs = ms; return true;
                default: return false;
            }
        }
    }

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
