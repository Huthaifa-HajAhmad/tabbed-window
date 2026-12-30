using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TabbedWindow.Core;

namespace TabbedWindow.Platform;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(UpdateManifest))]
internal sealed partial class UpdateJsonContext : JsonSerializerContext;

/// <summary>
/// Fetches and validates the HTTPS GitHub Releases update manifest with strict redirect
/// re-validation and bounded streaming reads, and verifies downloaded payloads fail-closed.
/// Never runs automatically unless AutoDaily is opted in.
/// </summary>
public sealed class UpdateChecker : IDisposable
{
    private const long MaxManifestBytes = 65_536;
    private const long MaxPayloadBytes = 250L * 1024 * 1024;
    private const int MaxRedirects = 5;

    private readonly HttpClient _http;
    private readonly IUpdatePayloadVerifier _verifier;
    private readonly string _manifestUrl;
    private readonly IReadOnlyCollection<string>? _allowedHosts;

    public UpdateChecker(
        string? manifestUrl = null,
        IUpdatePayloadVerifier? verifier = null,
        HttpMessageHandler? handler = null,
        IReadOnlyCollection<string>? allowedHosts = null)
    {
        _manifestUrl = string.IsNullOrWhiteSpace(manifestUrl) ? UpdateManifestValidator.DefaultManifestUrl : manifestUrl;
        _verifier = verifier ?? new AuthenticodeVerifier(Environment.GetEnvironmentVariable("TW_EXPECTED_PUBLISHER"));
        _allowedHosts = allowedHosts;
        _http = handler is not null
            ? new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(15) }
            : new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"TabbedWindow/{AppVersionInfo.CurrentVersion}");
    }

    public async Task<UpdateCheckResult> CheckAsync(string currentVersion, int currentOsBuild, CancellationToken ct = default)
    {
        (HttpResponseMessage? resp, string? navError) = await SendValidatedRedirectsAsync(_manifestUrl, ct).ConfigureAwait(false);
        if (resp is null)
        {
            return new UpdateCheckResult(false, false, currentVersion, null, null, null, null, navError ?? "Update request blocked.");
        }

        using (resp)
        {
            try
            {
                if (resp.StatusCode == HttpStatusCode.NotFound)
                {
                    return new UpdateCheckResult(false, false, currentVersion, null, null, null, null, "No published version was found, so there is nothing to update to yet.");
                }

                if (!resp.IsSuccessStatusCode)
                {
                    return new UpdateCheckResult(false, false, currentVersion, null, null, null, null, $"Update server returned HTTP {(int)resp.StatusCode}.");
                }

                string? json = await ReadBoundedUtf8Async(resp.Content, MaxManifestBytes, ct).ConfigureAwait(false);
                if (json is null)
                {
                    return new UpdateCheckResult(false, false, currentVersion, null, null, null, null, "Update manifest exceeded size limit.");
                }

                UpdateManifest? manifest = JsonSerializer.Deserialize(json, UpdateJsonContext.Default.UpdateManifest);
                UpdateManifestValidationResult check = UpdateManifestValidator.Validate(manifest, currentVersion, currentOsBuild, _allowedHosts);
                if (!check.IsValid || check.Manifest is null)
                {
                    return new UpdateCheckResult(false, false, currentVersion, manifest?.Version, null, null, null, check.Error ?? "Invalid update manifest.");
                }

                string msg = check.IsUpdateAvailable
                    ? $"Update {check.Manifest.Version} is available (current: {currentVersion})."
                    : $"Tabbed Window {currentVersion} is up to date.";
                return new UpdateCheckResult(
                    true, check.IsUpdateAvailable, currentVersion, check.Manifest.Version,
                    check.Manifest.InstallerUrl, check.Manifest.InstallerSha256, check.Manifest.ReleaseNotesUrl, msg);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException)
            {
                return new UpdateCheckResult(false, false, currentVersion, null, null, null, null, $"Could not check for updates: {ex.Message}");
            }
        }
    }

    public async Task<PayloadVerificationResult> DownloadAndVerifyAsync(
        string payloadUrl,
        string expectedSha256,
        string destinationFilePath,
        CancellationToken ct = default)
    {
        (HttpResponseMessage? resp, string? navError) = await SendValidatedRedirectsAsync(payloadUrl, ct).ConfigureAwait(false);
        if (resp is null) { return new(false, navError ?? "Payload URL is not an allowed HTTPS release host."); }

        string? dir = Path.GetDirectoryName(destinationFilePath);
        if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); }
        string tempPath = $"{destinationFilePath}.{Guid.NewGuid():N}.part";
        bool moved = false;

        using (resp)
        {
            try
            {
                if (!resp.IsSuccessStatusCode) { return new(false, $"Download failed with HTTP {(int)resp.StatusCode}."); }
                if (resp.Content.Headers.ContentLength > MaxPayloadBytes) { return new(false, "Update payload exceeded maximum allowed size."); }
                if (!await StreamToFileAsync(resp.Content, tempPath, ct).ConfigureAwait(false))
                {
                    return new(false, "Update payload exceeded maximum allowed size.");
                }

                PayloadVerificationResult verified = _verifier.VerifyFile(tempPath, expectedSha256);
                if (!verified.IsValid) { return verified; }

                File.Move(tempPath, destinationFilePath, overwrite: true);
                moved = true;
                return verified;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
            {
                return new(false, $"Update download failed: {ex.Message}");
            }
            finally
            {
                if (!moved) { TryDelete(tempPath); }
            }
        }
    }

    public void Dispose() => _http.Dispose();

    private async Task<(HttpResponseMessage? Response, string? Error)> SendValidatedRedirectsAsync(string initialUrl, CancellationToken ct)
    {
        string currentUrl = initialUrl;
        for (int hop = 0; hop <= MaxRedirects; hop++)
        {
            if (!UpdateManifestValidator.IsAllowedHttpsUrl(currentUrl, _allowedHosts))
            {
                return (null, "Blocked URL: update requests must use HTTPS on an allowed release host.");
            }

            try
            {
                HttpResponseMessage resp = await _http.GetAsync(currentUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!IsRedirect(resp.StatusCode)) { return (resp, null); }

                Uri? location = resp.Headers.Location;
                resp.Dispose();
                if (location is null || !Uri.TryCreate(new Uri(currentUrl), location, out Uri? next))
                {
                    return (null, "Update server returned an invalid redirect location.");
                }

                currentUrl = next.AbsoluteUri;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
            {
                return (null, $"Could not reach update server: {ex.Message}");
            }
        }

        return (null, "Update request exceeded maximum redirect count.");
    }

    private static bool IsRedirect(HttpStatusCode code) =>
        code is HttpStatusCode.MovedPermanently or HttpStatusCode.Found
            or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static async Task<string?> ReadBoundedUtf8Async(HttpContent content, long maxBytes, CancellationToken ct)
    {
        if (content.Headers.ContentLength > maxBytes) { return null; }
        await using Stream stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using MemoryStream ms = new();
        byte[] buffer = new byte[4096];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maxBytes) { return null; }
            ms.Write(buffer, 0, read);
        }

        ReadOnlySpan<byte> bytes = ms.GetBuffer().AsSpan(0, (int)ms.Length);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            bytes = bytes[3..];
        }

        return Encoding.UTF8.GetString(bytes);
    }

    private static async Task<bool> StreamToFileAsync(HttpContent content, string tempPath, CancellationToken ct)
    {
        await using Stream src = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using FileStream dst = File.Create(tempPath);
        byte[] buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > MaxPayloadBytes) { return false; }
            await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }

        return true;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) { File.Delete(path); } }
        catch (IOException) { }
    }
}
