using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace TabbedWindow.Integration.Tests;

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
    public static string FixtureExe => FindSiblingBuildOutput("tests", "TabbedWindow.FixtureApp", "TabbedWindow.FixtureApp.exe");
    public static string AgentExe => FindSiblingBuildOutput("src", "TabbedWindow.Agent", "TabbedWindow.Agent.exe");
    public static string SettingsExe => FindSiblingBuildOutput("src", "TabbedWindow.Settings", "TabbedWindow.Settings.exe", "x64", "win-x64");

    public static LaunchedFixture LaunchFixture(string title, int x, int y, int width = 640, int height = 420, int minWidth = 200, int minHeight = 140, bool translucent = false, string? backgroundHex = null, string? titleBarHex = null)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"wt-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string readyFile = Path.Combine(tempDir, "ready.json");

        string args = $"--title \"{title}\" --x {x} --y {y} --width {width} --height {height} --min-width {minWidth} --min-height {minHeight} --ready-file \"{readyFile}\"";
        if (translucent) { args += " --translucent"; }
        if (backgroundHex is not null) { args += $" --bg-hex {backgroundHex}"; }

        if (titleBarHex is not null) { args += $" --title-bar-hex {titleBarHex}"; }

        Process process = Process.Start(new ProcessStartInfo(FixtureExe, args) { UseShellExecute = false })
            ?? throw new InvalidOperationException("Failed to start TabbedWindow.FixtureApp.");

        nint hwnd = WaitForHwnd(readyFile, "Hwnd");
        RaiseAboveOtherApps(hwnd);
        return new LaunchedFixture(process, hwnd, process.Id, tempDir);
    }

    // Windows ignores a plain "move to top" from a background process while another app is active.
    // Making the window "always on top" for a moment leaves it in front of the normal windows.
    public static void RaiseAboveOtherApps(nint hwnd)
    {
        const uint noMoveSizeActivate = 0x0013;
        _ = SetWindowPos(hwnd, -1, 0, 0, 0, 0, noMoveSizeActivate); // HWND_TOPMOST
        _ = SetWindowPos(hwnd, -2, 0, 0, 0, 0, noMoveSizeActivate); // HWND_NOTOPMOST
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);

    public static nint WaitForJsonPropertyLong(string jsonPath, string propertyName, int timeoutMs = 8000)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (File.Exists(jsonPath) && TryRead(jsonPath) is { } json)
            {
                using JsonDocument doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty(propertyName, out JsonElement prop))
                {
                    return (nint)prop.GetInt64();
                }
            }

            Thread.Sleep(25);
        }

        throw new TimeoutException($"Timed out waiting for {propertyName} in {jsonPath}.");
    }

    // Another program, such as a virus scanner, can hold a new file open for a moment.
    private static string? TryRead(string path)
    {
        try { return File.ReadAllText(path); }
        catch (IOException) { return null; }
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

    private static string FindSiblingBuildOutput(string folder, string projectName, string exeName, string platformFolder = "", string runtimeFolder = "")
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            string release = Path.Combine(dir.FullName, folder, projectName, "bin", platformFolder, "Release", "net10.0-windows10.0.26100.0", runtimeFolder, exeName);
            if (File.Exists(release)) { return release; }
            string debug = Path.Combine(dir.FullName, folder, projectName, "bin", platformFolder, "Debug", "net10.0-windows10.0.26100.0", runtimeFolder, exeName);
            if (File.Exists(debug)) { return debug; }
        }

        throw new FileNotFoundException($"Could not locate {exeName}. Build the solution first.");
    }
}
