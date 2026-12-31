using Microsoft.Win32;

namespace TabbedWindow.Platform;

/// <summary>
/// Manages the optional per-user Start-with-Windows entry under HKCU Run.
/// Uses HKCU (current user hive) so no administrator elevation prompt is ever required.
/// </summary>
public sealed class StartupRegistration
{
    public const string DefaultRunSubKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultValueName = "TabbedWindow";
    /// <summary>Tells the app that Windows started it, and not the user.</summary>
    public const string StartupFlag = "--startup";

    private readonly string _subKeyPath;
    private readonly string _valueName;

    public StartupRegistration(string? subKeyPath = null, string? valueName = null)
    {
        _subKeyPath = string.IsNullOrWhiteSpace(subKeyPath) ? DefaultRunSubKeyPath : subKeyPath;
        _valueName = string.IsNullOrWhiteSpace(valueName) ? DefaultValueName : valueName;
    }

    public bool IsEnabled()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(_subKeyPath, writable: false);
        string? raw = key?.GetValue(_valueName) as string;
        return !string.IsNullOrWhiteSpace(raw);
    }

    public string? GetCommandLine()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(_subKeyPath, writable: false);
        return key?.GetValue(_valueName) as string;
    }

    public void SetEnabled(bool enabled, string? executablePath = null)
    {
        if (!enabled)
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(_subKeyPath, writable: true);
            key?.DeleteValue(_valueName, throwOnMissingValue: false);
            return;
        }

        string exe = string.IsNullOrWhiteSpace(executablePath)
            ? (Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "TabbedWindow.Agent.exe"))
            : executablePath;
        if (!File.Exists(exe))
        {
            throw new FileNotFoundException("Cannot enable Start with Windows because the executable was not found.", exe);
        }

        using RegistryKey runKey = Registry.CurrentUser.CreateSubKey(_subKeyPath, writable: true);
        runKey.SetValue(_valueName, $"\"{Path.GetFullPath(exe)}\" {StartupFlag}", RegistryValueKind.String);
    }
}
