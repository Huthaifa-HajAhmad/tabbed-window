using System.Reflection;

namespace WindowsTabber.Platform;

/// <summary>
/// Provides the current application version and Windows OS build number without reflection-heavy lookups.
/// </summary>
public static class AppVersionInfo
{
    public const string DefaultVersion = "1.0.0";

    public static string CurrentVersion { get; } = ResolveVersion();
    public static int CurrentOsBuild { get; } = Environment.OSVersion.Version.Build;
    public static string UserDataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WindowsTabber");

    private static string ResolveVersion()
    {
        AssemblyInformationalVersionAttribute? attr = typeof(AppVersionInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        if (!string.IsNullOrWhiteSpace(attr?.InformationalVersion))
        {
            string raw = attr.InformationalVersion;
            int plusIdx = raw.IndexOf('+');
            return plusIdx > 0 ? raw[..plusIdx] : raw;
        }

        Version? ver = typeof(AppVersionInfo).Assembly.GetName().Version;
        return ver is not null ? $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}" : DefaultVersion;
    }
}
