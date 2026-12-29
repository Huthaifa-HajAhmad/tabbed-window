using System.Text.Json;
using System.Text.Json.Serialization;
using WindowsTabber.Core;

namespace WindowsTabber.Platform;

public sealed record WorkspaceLoadResult(
    WorkspaceDocument Document,
    IReadOnlyList<string> Warnings,
    bool UsedFallbackForMalformedFile);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    WriteIndented = true)]
[JsonSerializable(typeof(WorkspaceDocument))]
internal sealed partial class WorkspaceJsonContext : JsonSerializerContext;

/// <summary>
/// Reads and atomically saves %LOCALAPPDATA%\WindowsTabber\workspaces.json.
/// Never overwrites a malformed workspace file; returns an empty document with warnings instead.
/// </summary>
public sealed class WorkspaceStore
{
    private readonly string _filePath;

    public WorkspaceStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WindowsTabber",
            "workspaces.json");
    }

    public string FilePath => _filePath;

    public WorkspaceLoadResult LoadOrDefault()
    {
        if (!File.Exists(_filePath))
        {
            return new WorkspaceLoadResult(WorkspaceDocument.Empty, [], UsedFallbackForMalformedFile: false);
        }

        try
        {
            string json = File.ReadAllText(_filePath);
            WorkspaceDocument? raw = JsonSerializer.Deserialize(json, WorkspaceJsonContext.Default.WorkspaceDocument);
            WorkspaceDocument normalized = WorkspaceValidator.Normalize(raw);
            return new WorkspaceLoadResult(normalized, [], UsedFallbackForMalformedFile: false);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            return new WorkspaceLoadResult(
                WorkspaceDocument.Empty,
                [$"Could not read workspaces.json ({ex.Message}); leaving your file untouched."],
                UsedFallbackForMalformedFile: true);
        }
    }

    public void SaveAtomic(WorkspaceDocument document)
    {
        string? directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        WorkspaceDocument normalized = WorkspaceValidator.Normalize(document);
        string json = JsonSerializer.Serialize(normalized, WorkspaceJsonContext.Default.WorkspaceDocument);
        string tempPath = $"{_filePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _filePath, overwrite: true);
    }

    public WorkspaceDocument Upsert(WorkspaceDefinition workspace)
    {
        WorkspaceLoadResult loaded = LoadOrDefault();
        if (loaded.UsedFallbackForMalformedFile)
        {
            throw new InvalidOperationException("Cannot modify workspaces.json while it contains invalid JSON.");
        }

        List<WorkspaceDefinition> items = [.. loaded.Document.Workspaces.Where(w => w.Id != workspace.Id && !w.Name.Equals(workspace.Name, StringComparison.OrdinalIgnoreCase))];
        items.Add(workspace);
        WorkspaceDocument next = new(WorkspaceDocument.CurrentVersion, items);
        SaveAtomic(next);
        return WorkspaceValidator.Normalize(next);
    }

    public WorkspaceDocument Delete(Guid workspaceId)
    {
        WorkspaceLoadResult loaded = LoadOrDefault();
        if (loaded.UsedFallbackForMalformedFile)
        {
            throw new InvalidOperationException("Cannot modify workspaces.json while it contains invalid JSON.");
        }

        List<WorkspaceDefinition> items = [.. loaded.Document.Workspaces.Where(w => w.Id != workspaceId)];
        WorkspaceDocument next = new(WorkspaceDocument.CurrentVersion, items);
        SaveAtomic(next);
        return next;
    }
}
