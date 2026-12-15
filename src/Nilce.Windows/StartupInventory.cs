using System.Runtime.Versioning;
using Microsoft.Win32;
using Nilce.Core;
using Nilce.Core.Models;

namespace Nilce.Windows;

/// <summary>Lists programs that start with Windows (Run keys and Startup folders), skipping ones disabled in Task Manager.</summary>
[SupportedOSPlatform("windows")]
public static class StartupInventory
{
    private const string Run = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static Reading<IReadOnlyList<StartupItem>> Read()
    {
        try
        {
            var items = new List<StartupItem>();
            AddRunKey(items, Registry.CurrentUser, Run, "HKCU Run", Approved + "Run");
            AddRunKey(items, Registry.LocalMachine, Run, "HKLM Run", Approved + "Run");
            AddRunKey(items, Registry.LocalMachine, Run32, "HKLM Run (32-bit)", Approved + "Run32");
            AddFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.Startup), "User Startup folder", Registry.CurrentUser);
            AddFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "Common Startup folder", Registry.LocalMachine);
            return Reading<IReadOnlyList<StartupItem>>.Of(items);
        }
        catch (Exception ex)
        {
            Log.Warn($"Startup inventory: {ex.Message}");
            return Reading<IReadOnlyList<StartupItem>>.Unavailable(ex.Message);
        }
    }

    private static void AddRunKey(List<StartupItem> items, RegistryKey hive, string path, string location, string approvedPath)
    {
        using var key = hive.OpenSubKey(path);
        if (key is null) return;
        using var approved = hive.OpenSubKey(approvedPath);
        foreach (var name in key.GetValueNames())
        {
            if (string.IsNullOrEmpty(name) || IsDisabled(approved, name)) continue;
            items.Add(new StartupItem(name, key.GetValue(name)?.ToString() ?? "", location));
        }
    }

    private static void AddFolder(List<StartupItem> items, string folder, string location, RegistryKey hive)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
        using var approved = hive.OpenSubKey(Approved + "StartupFolder");
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            var name = Path.GetFileName(file);
            if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || IsDisabled(approved, name)) continue;
            items.Add(new StartupItem(Path.GetFileNameWithoutExtension(file), file, location));
        }
    }

    /// <summary>Task Manager stores a 12-byte value; an odd first byte means disabled.</summary>
    private static bool IsDisabled(RegistryKey? approved, string name)
        => approved?.GetValue(name) is byte[] { Length: > 0 } data && (data[0] & 1) == 1;
}
