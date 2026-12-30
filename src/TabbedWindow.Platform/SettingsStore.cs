using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using TabbedWindow.Core;

namespace TabbedWindow.Platform;

public sealed record SettingsLoadResult(
    AppSettings Settings,
    IReadOnlyList<string> Warnings,
    bool UsedFallbackForMalformedFile);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    WriteIndented = true,
    Converters = [typeof(JsonStringEnumConverter<InactiveWindowMode>), typeof(JsonStringEnumConverter<BackdropTier>), typeof(JsonStringEnumConverter<GroupingModifier>), typeof(JsonStringEnumConverter<TabStripStyle>), typeof(JsonStringEnumConverter<ColorTheme>), typeof(JsonStringEnumConverter<ColorMode>), typeof(JsonStringEnumConverter<CloseButtonVisibility>), typeof(JsonStringEnumConverter<UpdateCheckPolicy>)])]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

/// <summary>
/// Reads and atomically creates %LOCALAPPDATA%\TabbedWindow\settings.json.
/// Never overwrites a malformed user file; returns safe defaults and clear warnings instead.
/// </summary>
public sealed partial class SettingsStore
{
    private readonly string _filePath;

    public SettingsStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TabbedWindow",
            "settings.json");
    }

    public string FilePath => _filePath;

    public SettingsLoadResult LoadOrDefault()
    {
        if (!File.Exists(_filePath))
        {
            return new SettingsLoadResult(AppSettings.Default, [], UsedFallbackForMalformedFile: false);
        }

        try
        {
            string json = File.ReadAllText(_filePath);
            string? rawModifier = TryReadRawModifier(json);
            if (AppSettingsValidator.IsConflictingModifier(rawModifier))
            {
                return BuildShiftFallback(json);
            }

            AppSettings? raw = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings);
            SettingsValidationResult validated = AppSettingsValidator.Validate(raw, rawModifier);
            return new SettingsLoadResult(validated.Settings, validated.Warnings, UsedFallbackForMalformedFile: false);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            return new SettingsLoadResult(
                AppSettings.Default,
                [$"Could not read settings.json ({ex.Message}); using defaults without overwriting your file."],
                UsedFallbackForMalformedFile: true);
        }
    }

    public void EnsureFileExists(AppSettings? seed = null)
    {
        if (File.Exists(_filePath))
        {
            return;
        }

        SaveAtomic(seed ?? AppSettings.Default);
    }

    public void SaveAtomic(AppSettings settings)
    {
        string? directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        SettingsValidationResult validated = AppSettingsValidator.Validate(settings);
        string json = JsonSerializer.Serialize(validated.Settings, SettingsJsonContext.Default.AppSettings);
        string tempPath = $"{_filePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _filePath, overwrite: true);
    }

    private static string? TryReadRawModifier(string json)
    {
        JsonDocumentOptions options = new()
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };
        using JsonDocument doc = JsonDocument.Parse(json, options);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) { return null; }
        foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
        {
            if (prop.Name.Equals("groupingModifier", StringComparison.OrdinalIgnoreCase)
                && prop.Value.ValueKind == JsonValueKind.String)
            {
                return prop.Value.GetString();
            }
        }

        return null;
    }

    private static SettingsLoadResult BuildShiftFallback(string json)
    {
        string patched = ShiftModifierPropertyRegex().Replace(json, "\"groupingModifier\": \"Ctrl\"");
        try
        {
            AppSettings? parsed = JsonSerializer.Deserialize(patched, SettingsJsonContext.Default.AppSettings);
            SettingsValidationResult validated = AppSettingsValidator.Validate(parsed, "Shift");
            return new SettingsLoadResult(validated.Settings, validated.Warnings, UsedFallbackForMalformedFile: false);
        }
        catch (JsonException)
        {
            return new SettingsLoadResult(
                AppSettings.Default,
                ["groupingModifier 'Shift' conflicts with PowerToys FancyZones; fell back to Ctrl."],
                UsedFallbackForMalformedFile: false);
        }
    }

    [GeneratedRegex("\"groupingModifier\"\\s*:\\s*\"Shift\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ShiftModifierPropertyRegex();
}
