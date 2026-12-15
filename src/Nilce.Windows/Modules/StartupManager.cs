using System.Runtime.Versioning;
using Microsoft.Win32;
using Nilce.Core;

namespace Nilce.Windows.Modules;

public sealed record StartupEntry(string Name, string Command, string Location, bool Enabled, bool IsMachineWide, string ApprovedSubKey, string ValueName);

/// <summary>Lists startup programs and enables/disables them the same way Task Manager does (StartupApproved), which is fully reversible.</summary>
[SupportedOSPlatform("windows")]
public static class StartupManager
{
    private const string RunPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32Path = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static IReadOnlyList<StartupEntry> List()
    {
        var items = new List<StartupEntry>();
        AddRun(items, Registry.CurrentUser, RunPath, "Current user (Run)", false, "Run");
        AddRun(items, Registry.LocalMachine, RunPath, "All users (Run)", true, "Run");
        AddRun(items, Registry.LocalMachine, Run32Path, "All users, 32-bit (Run)", true, "Run32");
        AddFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Current user (Startup folder)", Registry.CurrentUser, false);
        AddFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "All users (Startup folder)", Registry.LocalMachine, true);
        return items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void AddRun(List<StartupEntry> items, RegistryKey hive, string path, string location, bool machine, string approvedName)
    {
        using var key = hive.OpenSubKey(path);
        if (key is null) return;
        using var approved = hive.OpenSubKey(ApprovedRoot + approvedName);
        foreach (var name in key.GetValueNames())
            if (!string.IsNullOrEmpty(name))
                items.Add(new StartupEntry(name, key.GetValue(name)?.ToString() ?? "", location, !IsDisabled(approved, name), machine, approvedName, name));
    }

    private static void AddFolder(List<StartupEntry> items, string folder, string location, RegistryKey hive, bool machine)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
        using var approved = hive.OpenSubKey(ApprovedRoot + "StartupFolder");
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            var fn = Path.GetFileName(file);
            if (fn.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
            items.Add(new StartupEntry(Path.GetFileNameWithoutExtension(file), file, location, !IsDisabled(approved, fn), machine, "StartupFolder", fn));
        }
    }

    private static bool IsDisabled(RegistryKey? approved, string name)
        => approved?.GetValue(name) is byte[] { Length: > 0 } d && (d[0] & 1) == 1;

    /// <summary>Returns null on success or an error message. Machine-wide entries need administrator rights.</summary>
    public static string? SetEnabled(StartupEntry entry, bool enabled)
    {
        try
        {
            var hive = entry.IsMachineWide ? Registry.LocalMachine : Registry.CurrentUser;
            using var key = hive.CreateSubKey(ApprovedRoot + entry.ApprovedSubKey, writable: true);
            var data = new byte[12];
            data[0] = enabled ? (byte)0x02 : (byte)0x03;
            if (!enabled) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
            key.SetValue(entry.ValueName, data, RegistryValueKind.Binary);
            // Verify what Windows now reports.
            using var check = hive.OpenSubKey(ApprovedRoot + entry.ApprovedSubKey);
            bool nowDisabled = IsDisabled(check, entry.ValueName);
            if (nowDisabled == enabled) return "Windows did not accept the change.";
            Log.Info($"Startup item '{entry.Name}' {(enabled ? "enabled" : "disabled")}");
            return null;
        }
        catch (UnauthorizedAccessException) { return "This item applies to all users. Restart NILCE as administrator to change it."; }
        catch (System.Security.SecurityException) { return "This item applies to all users. Restart NILCE as administrator to change it."; }
        catch (Exception ex) { return ex.Message; }
    }
}
