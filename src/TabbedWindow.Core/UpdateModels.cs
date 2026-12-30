using System.Globalization;
using System.Text.Json.Serialization;

namespace TabbedWindow.Core;

/// <summary>
/// Controls how Tabbed Window checks GitHub Releases for updates.
/// Manual check only is the locked default; AutoDaily is opt-in.
/// </summary>
public enum UpdateCheckPolicy
{
    Manual = 0,
    AutoDaily = 1,
    Disabled = 2
}

/// <summary>
/// Signed release update manifest published alongside GitHub Release artifacts.
/// </summary>
public sealed record UpdateManifest(
    int SchemaVersion,
    string Version,
    DateTimeOffset PublishedAtUtc,
    string InstallerUrl,
    string InstallerSha256,
    string? PortableZipUrl,
    string? PortableZipSha256,
    string? ReleaseNotesUrl,
    int MinimumOsBuild = 22000);

public sealed record UpdateManifestValidationResult(
    bool IsValid,
    bool IsUpdateAvailable,
    string? Error,
    UpdateManifest? Manifest = null);

public sealed record UpdateCheckResult(
    bool Succeeded,
    bool UpdateAvailable,
    string CurrentVersion,
    string? LatestVersion,
    string? InstallerUrl,
    string? InstallerSha256,
    string? ReleaseNotesUrl,
    string? Message)
{
    /// <summary>The page where a person can download the new version.</summary>
    [JsonIgnore]
    public string DownloadPageUrl =>
        UpdateManifestValidator.IsReleasePageUrl(ReleaseNotesUrl) ? ReleaseNotesUrl! : UpdateManifestValidator.LatestReleasePageUrl;
}

/// <summary>
/// Parses and compares Semantic Versions (MAJOR.MINOR.PATCH[-prerelease]) without external packages.
/// </summary>
public static class SemVerComparer
{
    private readonly record struct ParsedSemVer(int Major, int Minor, int Patch, string[] PreRelease);

    public static bool TryCompare(string? left, string? right, out int comparison)
    {
        comparison = 0;
        if (!TryParse(left, out ParsedSemVer a) || !TryParse(right, out ParsedSemVer b))
        {
            return false;
        }

        comparison = a.Major.CompareTo(b.Major);
        if (comparison != 0) { return true; }
        comparison = a.Minor.CompareTo(b.Minor);
        if (comparison != 0) { return true; }
        comparison = a.Patch.CompareTo(b.Patch);
        if (comparison != 0) { return true; }
        comparison = ComparePreRelease(a.PreRelease, b.PreRelease);
        return true;
    }

    private static bool TryParse(string? raw, out ParsedSemVer parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(raw)) { return false; }

        string cleaned = raw.Trim();
        if (cleaned.StartsWith('v') || cleaned.StartsWith('V')) { cleaned = cleaned[1..]; }
        // A version may become part of a file name, so path characters are refused here, also in the parts that are not compared.
        if (!cleaned.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '+')) { return false; }
        int plusIdx = cleaned.IndexOf('+');
        if (plusIdx >= 0) { cleaned = cleaned[..plusIdx]; }

        string core = cleaned;
        string[] pre = [];
        int dashIdx = cleaned.IndexOf('-');
        if (dashIdx >= 0)
        {
            core = cleaned[..dashIdx];
            string preText = cleaned[(dashIdx + 1)..];
            if (string.IsNullOrEmpty(preText)) { return false; }
            pre = preText.Split('.');
            if (pre.Any(string.IsNullOrEmpty)) { return false; }
        }

        string[] parts = core.Split('.');
        if (parts.Length != 3
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int patch))
        {
            return false;
        }

        parsed = new ParsedSemVer(major, minor, patch, pre);
        return true;
    }

    private static int ComparePreRelease(string[] left, string[] right)
    {
        if (left.Length == 0 && right.Length == 0) { return 0; }
        if (left.Length == 0) { return 1; }
        if (right.Length == 0) { return -1; }

        int count = Math.Min(left.Length, right.Length);
        for (int i = 0; i < count; i++)
        {
            bool lNum = int.TryParse(left[i], NumberStyles.None, CultureInfo.InvariantCulture, out int lVal);
            bool rNum = int.TryParse(right[i], NumberStyles.None, CultureInfo.InvariantCulture, out int rVal);
            int cmp = (lNum, rNum) switch
            {
                (true, true) => lVal.CompareTo(rVal),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.Compare(left[i], right[i], StringComparison.Ordinal)
            };
            if (cmp != 0) { return cmp; }
        }

        return left.Length.CompareTo(right.Length);
    }
}

/// <summary>
/// Validates remote update manifests strictly (fail-closed) before any download or UI prompt.
/// </summary>
public static class UpdateManifestValidator
{
    public const int CurrentSchemaVersion = 1;
    public const string DefaultManifestUrl =
        "https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/latest/download/update-manifest.json";
    public const string LatestReleasePageUrl = "https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/latest";
    public const string DefaultGitHubReleasePathPrefix = "/Huthaifa-HajAhmad/tabbed-window/releases/";

    private static readonly string[] DefaultAllowedHosts =
    [
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com"
    ];

    public static UpdateManifestValidationResult Validate(
        UpdateManifest? manifest,
        string currentVersion,
        int currentOsBuild,
        IReadOnlyCollection<string>? allowedHosts = null)
    {
        if (manifest is null) { return Fail("Update manifest was empty or unreadable."); }
        if (manifest.SchemaVersion != CurrentSchemaVersion) { return Fail($"Unsupported manifest schema version {manifest.SchemaVersion}."); }
        if (!SemVerComparer.TryCompare(manifest.Version, currentVersion, out int cmp)) { return Fail($"Invalid manifest version '{manifest.Version}'."); }

        if (!IsAllowedHttpsUrl(manifest.InstallerUrl, allowedHosts)) { return Fail("Installer URL must use HTTPS on an allowed release host."); }
        if (!IsValidSha256(manifest.InstallerSha256)) { return Fail("Installer SHA-256 digest is missing or invalid."); }

        bool hasZipUrl = !string.IsNullOrWhiteSpace(manifest.PortableZipUrl);
        bool hasZipHash = !string.IsNullOrWhiteSpace(manifest.PortableZipSha256);
        if (hasZipUrl != hasZipHash)
        {
            return Fail("Portable ZIP URL and SHA-256 digest must both be present or both omitted.");
        }

        if (hasZipUrl && !IsAllowedHttpsUrl(manifest.PortableZipUrl, allowedHosts))
        {
            return Fail("Portable ZIP URL must use HTTPS on an allowed release host.");
        }

        if (hasZipHash && !IsValidSha256(manifest.PortableZipSha256))
        {
            return Fail("Portable ZIP SHA-256 digest is invalid.");
        }

        if (!string.IsNullOrWhiteSpace(manifest.ReleaseNotesUrl) && !IsAllowedHttpsUrl(manifest.ReleaseNotesUrl, allowedHosts))
        {
            return Fail("Release notes URL must use HTTPS on an allowed release host.");
        }

        if (manifest.MinimumOsBuild > currentOsBuild)
        {
            return Fail($"Update requires Windows build {manifest.MinimumOsBuild} or newer (current: {currentOsBuild}).");
        }

        return new UpdateManifestValidationResult(true, cmp > 0, null, manifest);
    }

    /// <summary>True only for release pages of this project. The other allowed hosts serve files, not pages.</summary>
    public static bool IsReleasePageUrl(string? rawUrl) =>
        IsAllowedHttpsUrl(rawUrl) && string.Equals(new Uri(rawUrl!.Trim()).Host, "github.com", StringComparison.OrdinalIgnoreCase);

    public static bool IsAllowedHttpsUrl(string? rawUrl, IReadOnlyCollection<string>? allowedHosts = null)
    {
        if (string.IsNullOrWhiteSpace(rawUrl) || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) { return false; }
        if (!string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort) { return false; }

        bool usingDefaults = allowedHosts is null;
        IReadOnlyCollection<string> hosts = allowedHosts ?? DefaultAllowedHosts;
        if (!hosts.Any(h => string.Equals(uri.Host, h, StringComparison.OrdinalIgnoreCase))) { return false; }

        if (usingDefaults && string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            && !uri.AbsolutePath.StartsWith(DefaultGitHubReleasePathPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    public static bool IsValidSha256(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) { return false; }
        string trimmed = digest.Trim();
        return trimmed.Length == 64 && trimmed.All(Uri.IsHexDigit);
    }

    private static UpdateManifestValidationResult Fail(string error) => new(false, false, error);
}
