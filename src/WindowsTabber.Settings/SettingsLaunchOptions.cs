namespace WindowsTabber.Settings;

public sealed record SettingsLaunchOptions(
    string? PipeName,
    string? SettingsPath,
    string? WorkspacesPath,
    string InitialPage,
    int SmokeTestExitMs)
{
    public static SettingsLaunchOptions Parse(string[] args)
    {
        string? pipe = null, settings = null, workspaces = null;
        string page = "appearance";
        int smokeExitMs = 0;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (i + 1 >= args.Length) { break; }
            string val = args[i + 1];
            switch (arg)
            {
                case "--pipe-name": pipe = val; i++; break;
                case "--settings-path": settings = val; i++; break;
                case "--workspaces-path": workspaces = val; i++; break;
                case "--page": page = val.ToLowerInvariant(); i++; break;
                case "--smoke-test-exit-ms" when int.TryParse(val, out int ms): smokeExitMs = Math.Max(0, ms); i++; break;
            }
        }

        return new SettingsLaunchOptions(pipe, settings, workspaces, page, smokeExitMs);
    }
}
