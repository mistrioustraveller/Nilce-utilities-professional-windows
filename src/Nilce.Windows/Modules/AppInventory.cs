using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Nilce.Windows.Modules;

public sealed record InstalledApp(string Name, string Version, string Publisher, string InstallDate, long SizeBytes, string UninstallCommand, string Source);

[SupportedOSPlatform("windows")]
public static class AppInventory
{
    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Uninstall32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    public static IReadOnlyList<InstalledApp> List()
    {
        var apps = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);
        Read(Registry.LocalMachine, Uninstall, "Machine", apps);
        Read(Registry.LocalMachine, Uninstall32, "Machine (32-bit)", apps);
        Read(Registry.CurrentUser, Uninstall, "Current user", apps);
        return apps.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void Read(RegistryKey hive, string path, string source, Dictionary<string, InstalledApp> apps)
    {
        using var root = hive.OpenSubKey(path);
        if (root is null) return;
        foreach (var sub in root.GetSubKeyNames())
        {
            using var k = root.OpenSubKey(sub);
            if (k is null) continue;
            string? name = k.GetValue("DisplayName") as string;
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (k.GetValue("SystemComponent") is int sc && sc == 1) continue;
            if (k.GetValue("ParentKeyName") is not null) continue; // updates/patches
            string uninstall = (k.GetValue("QuietUninstallString") ?? k.GetValue("UninstallString")) as string ?? "";
            long size = k.GetValue("EstimatedSize") is int kb ? kb * 1024L : 0;
            string date = k.GetValue("InstallDate") as string ?? "";
            if (date.Length == 8 && DateTime.TryParseExact(date, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var d)) date = d.ToString("yyyy-MM-dd");
            apps[$"{name}|{k.GetValue("DisplayVersion")}"] = new InstalledApp(name.Trim(), k.GetValue("DisplayVersion") as string ?? "", k.GetValue("Publisher") as string ?? "", date, size, k.GetValue("UninstallString") as string ?? uninstall, source);
        }
    }
}
