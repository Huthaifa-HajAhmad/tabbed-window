using WindowsTabber.Core;

namespace WindowsTabber.Platform;

/// <summary>
/// Persists redacted local crash logs under %LOCALAPPDATA%\WindowsTabber\logs with bounded retention.
/// Never uploads anything over the network.
/// </summary>
public sealed class CrashLogStore
{
    public const int DefaultMaxFiles = 10;
    private readonly string _logsDirectory;
    private readonly int _maxFiles;

    public string LogsDirectory => _logsDirectory;

    public CrashLogStore(string? logsDirectory = null, int maxFiles = DefaultMaxFiles)
    {
        _logsDirectory = string.IsNullOrWhiteSpace(logsDirectory)
            ? Path.Combine(AppVersionInfo.UserDataDirectory, "logs")
            : logsDirectory;
        _maxFiles = Math.Max(1, maxFiles);
    }

    public string WriteCrashLog(Exception exception, string context, string? userProfileOverride = null)
    {
        Directory.CreateDirectory(_logsDirectory);
        string profile = userProfileOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string path = Path.Combine(_logsDirectory, $"crash-{now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.log");

        string safeContext = DiagnosticsRedactor.RedactText(context, profile);
        string details = DiagnosticsRedactor.RedactText(exception.ToString(), profile);
        string content =
            $"TimestampUtc: {now:O}{Environment.NewLine}" +
            $"AppVersion: {AppVersionInfo.CurrentVersion}{Environment.NewLine}" +
            $"OsVersion: {Environment.OSVersion.VersionString}{Environment.NewLine}" +
            $"Context: {safeContext}{Environment.NewLine}" +
            $"ExceptionType: {exception.GetType().FullName}{Environment.NewLine}" +
            $"Details:{Environment.NewLine}{details}{Environment.NewLine}";

        File.WriteAllText(path, content);
        PruneOldLogs();
        return path;
    }

    public string? TryGetLatestSummary()
    {
        if (!Directory.Exists(_logsDirectory)) { return null; }
        FileInfo? latest = new DirectoryInfo(_logsDirectory)
            .GetFiles("crash-*.log")
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault();
        if (latest is null) { return null; }

        try
        {
            string[] lines = File.ReadAllLines(latest.FullName);
            string type = lines.FirstOrDefault(l => l.StartsWith("ExceptionType:", StringComparison.Ordinal)) ?? string.Empty;
            string ts = lines.FirstOrDefault(l => l.StartsWith("TimestampUtc:", StringComparison.Ordinal)) ?? latest.LastWriteTimeUtc.ToString("O");
            return $"{latest.Name} ({ts}; {type})";
        }
        catch (IOException) { return latest.Name; }
    }

    public string ReadRecentLogs(int maxFiles = 3)
    {
        if (!Directory.Exists(_logsDirectory)) { return "No crash logs recorded."; }
        List<FileInfo> files = [.. new DirectoryInfo(_logsDirectory)
            .GetFiles("crash-*.log")
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Take(Math.Max(1, maxFiles))];
        if (files.Count == 0) { return "No crash logs recorded."; }

        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        List<string> chunks = new(files.Count);
        foreach (FileInfo file in files)
        {
            try
            {
                string raw = File.ReadAllText(file.FullName);
                chunks.Add($"=== {file.Name} ==={Environment.NewLine}{DiagnosticsRedactor.RedactText(raw, profile)}");
            }
            catch (IOException) { chunks.Add($"=== {file.Name} (unreadable) ==="); }
        }

        return string.Join(Environment.NewLine + Environment.NewLine, chunks);
    }

    private void PruneOldLogs()
    {
        List<FileInfo> files = [.. new DirectoryInfo(_logsDirectory)
            .GetFiles("crash-*.log")
            .OrderByDescending(f => f.LastWriteTimeUtc)];
        for (int i = _maxFiles; i < files.Count; i++)
        {
            try { files[i].Delete(); }
            catch (IOException) { }
        }
    }
}
