using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WindowsTabber.Core;

namespace WindowsTabber.Platform;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    Converters = [typeof(JsonStringEnumConverter<GroupDisplayMode>), typeof(JsonStringEnumConverter<UpdateCheckPolicy>)])]
[JsonSerializable(typeof(DiagnosticsSummary))]
[JsonSerializable(typeof(IReadOnlyList<DiagnosticsGroupEntry>))]
internal sealed partial class DiagnosticsJsonContext : JsonSerializerContext;

/// <summary>
/// Builds a local redacted diagnostics .zip bundle under %LOCALAPPDATA%\WindowsTabber\diagnostics.
/// Window titles and user profile paths are excluded by default unless the user opts in.
/// Performs zero network requests.
/// </summary>
public static class DiagnosticsBundleExporter
{
    public static string DefaultOutputDirectory =>
        Path.Combine(AppVersionInfo.UserDataDirectory, "diagnostics");

    public static string Export(
        DiagnosticsSummary summary,
        AppSettings settings,
        IReadOnlyList<DiagnosticsGroupEntry> groups,
        RecoveryJournal? journal,
        CrashLogStore? crashLogs,
        DiagnosticsExportOptions options,
        string? outputZipPath = null,
        string? userProfileOverride = null)
    {
        string targetPath = string.IsNullOrWhiteSpace(outputZipPath)
            ? Path.Combine(DefaultOutputDirectory, $"windows-tabber-diag-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.zip")
            : Path.GetFullPath(outputZipPath);
        string? dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); }

        string profile = userProfileOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        CrashLogStore logs = crashLogs ?? new CrashLogStore();
        AppSettings cleanSettings = DiagnosticsRedactor.SanitizeSettings(settings, options.IncludeWindowTitles);
        IReadOnlyList<DiagnosticsGroupEntry> cleanGroups = DiagnosticsRedactor.SanitizeGroups(groups, options.IncludeWindowTitles);
        DiagnosticsSummary cleanSummary = summary with
        {
            TitlesIncluded = options.IncludeWindowTitles,
            Warnings = [.. summary.Warnings.Select(w => DiagnosticsRedactor.RedactText(w, profile))],
            LastCrashSummary = summary.LastCrashSummary is null ? null : DiagnosticsRedactor.RedactText(summary.LastCrashSummary, profile)
        };

        string tempZip = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (ZipArchive zip = ZipFile.Open(tempZip, ZipArchiveMode.Create))
            {
                WriteTextEntry(zip, "summary.json", JsonSerializer.Serialize(cleanSummary, DiagnosticsJsonContext.Default.DiagnosticsSummary));
                WriteTextEntry(zip, "settings-redacted.json", DiagnosticsRedactor.RedactText(
                    JsonSerializer.Serialize(cleanSettings, SettingsJsonContext.Default.AppSettings), profile));
                WriteTextEntry(zip, "groups-summary.json", JsonSerializer.Serialize(cleanGroups, DiagnosticsJsonContext.Default.IReadOnlyListDiagnosticsGroupEntry));
                WriteTextEntry(zip, "journal-summary.txt", BuildJournalSummary(journal, profile));
                WriteTextEntry(zip, "recent-crashes.txt", DiagnosticsRedactor.RedactText(logs.ReadRecentLogs(3), profile));
            }

            File.Move(tempZip, targetPath, overwrite: true);
            return targetPath;
        }
        catch
        {
            try { if (File.Exists(tempZip)) { File.Delete(tempZip); } }
            catch (IOException) { }
            throw;
        }
    }

    private static string BuildJournalSummary(RecoveryJournal? journal, string profile)
    {
        if (journal is null) { return "No recovery journal provided."; }
        JournalDocument? doc = journal.TryLoad();
        if (doc is null) { return $"Journal absent or clean at {DiagnosticsRedactor.RedactText(journal.FilePath, profile)}."; }
        int memberCount = doc.Groups.Sum(g => g.Members.Count);
        return $"Journal version {doc.Version}: {doc.Groups.Count} groups, {memberCount} members.";
    }

    private static void WriteTextEntry(ZipArchive zip, string entryName, string content)
    {
        ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using Stream stream = entry.Open();
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }
}
