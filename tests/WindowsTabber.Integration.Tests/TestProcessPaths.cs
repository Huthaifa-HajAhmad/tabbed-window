using System.Diagnostics;
using System.Text.Json;

namespace WindowsTabber.Integration.Tests;

internal sealed record LaunchedFixture(Process Process, nint Hwnd, int Pid, string TempDir) : IDisposable
{
    public void Dispose()
    {
        if (!Process.HasExited)
        {
            Process.Kill(entireProcessTree: true);
            Process.WaitForExit(3000);
        }

        Process.Dispose();
        if (Directory.Exists(TempDir))
        {
            try { Directory.Delete(TempDir, recursive: true); } catch (IOException) { }
        }
    }
}

internal static class TestProcessPaths
{
    public static string FixtureExe => FindSiblingBuildOutput("tests", "WindowsTabber.FixtureApp", "WindowsTabber.FixtureApp.exe");
    public static string AgentExe => FindSiblingBuildOutput("src", "WindowsTabber.Agent", "WindowsTabber.Agent.exe");

    public static LaunchedFixture LaunchFixture(string title, int x, int y, int width = 640, int height = 420, int minWidth = 200, int minHeight = 140, bool translucent = false)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"wt-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string readyFile = Path.Combine(tempDir, "ready.json");

        string args = $"--title \"{title}\" --x {x} --y {y} --width {width} --height {height} --min-width {minWidth} --min-height {minHeight} --ready-file \"{readyFile}\"";
        if (translucent) { args += " --translucent"; }

        Process process = Process.Start(new ProcessStartInfo(FixtureExe, args) { UseShellExecute = false })
            ?? throw new InvalidOperationException("Failed to start WindowsTabber.FixtureApp.");

        nint hwnd = WaitForHwnd(readyFile, "Hwnd");
        return new LaunchedFixture(process, hwnd, process.Id, tempDir);
    }

    public static nint WaitForJsonPropertyLong(string jsonPath, string propertyName, int timeoutMs = 8000)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (File.Exists(jsonPath))
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
                if (doc.RootElement.TryGetProperty(propertyName, out JsonElement prop))
                {
                    return (nint)prop.GetInt64();
                }
            }

            Thread.Sleep(25);
        }

        throw new TimeoutException($"Timed out waiting for {propertyName} in {jsonPath}.");
    }

    public static long[] WaitForStripHwnds(string readyPath, int timeoutMs = 8000)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (File.Exists(readyPath))
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(readyPath));
                if (doc.RootElement.TryGetProperty("StripHwnds", out JsonElement arr))
                {
                    return [.. arr.EnumerateArray().Select(e => e.GetInt64())];
                }
            }

            Thread.Sleep(25);
        }

        throw new TimeoutException($"Timed out waiting for Agent ready file at {readyPath}.");
    }

    private static nint WaitForHwnd(string path, string propertyName) =>
        WaitForJsonPropertyLong(path, propertyName);

    private static string FindSiblingBuildOutput(string folder, string projectName, string exeName)
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            string release = Path.Combine(dir.FullName, folder, projectName, "bin", "Release", "net10.0-windows10.0.26100.0", exeName);
            if (File.Exists(release)) { return release; }
            string debug = Path.Combine(dir.FullName, folder, projectName, "bin", "Debug", "net10.0-windows10.0.26100.0", exeName);
            if (File.Exists(debug)) { return debug; }
        }

        throw new FileNotFoundException($"Could not locate {exeName}. Build the solution first.");
    }
}
