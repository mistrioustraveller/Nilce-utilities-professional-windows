namespace Nilce.Core;

/// <summary>User data lives in %LOCALAPPDATA%\NILCE so installs, upgrades and uninstalls never touch it.</summary>
public static class AppPaths
{
    private static string? _rootOverride;

    /// <summary>For tests only.</summary>
    public static void OverrideRoot(string? root) => _rootOverride = root;

    public static string Root => _rootOverride ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NILCE");

    public static string Reports => Ensure(Path.Combine(Root, "Reports"));
    public static string Logs => Ensure(Path.Combine(Root, "Logs"));
    public static string SettingsFile => Path.Combine(Ensure(Root), "settings.json");

    private static string Ensure(string dir)
    {
        Directory.CreateDirectory(dir);
        return dir;
    }
}
