using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Nilce.Core.Cleanup;

namespace Nilce.Windows.Modules;

[SupportedOSPlatform("windows")]
public static class CleanupLocations
{
    public static IReadOnlyList<CleanupLocation> All()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var list = new List<CleanupLocation>
        {
            new("temp-user", "Your temporary files", "Files programs left in your temp folder. Programs recreate what they need.", Path.GetTempPath(), CleanupRisk.Safe, TimeSpan.FromDays(1)),
            new("temp-win", "Windows temporary files", "Temporary files used by Windows and installers (needs administrator rights).", Path.Combine(win, "Temp"), CleanupRisk.Safe, TimeSpan.FromDays(1)),
            new("wu-cache", "Windows Update download cache", "Update files already installed. Windows downloads them again if needed (needs administrator rights).", Path.Combine(win, "SoftwareDistribution", "Download"), CleanupRisk.Safe, TimeSpan.FromDays(7)),
            new("crash-dumps", "Crash dump files", "Memory dumps from crashed programs. Keep them if you are investigating a crash.", Path.Combine(local, "CrashDumps"), CleanupRisk.Review, TimeSpan.Zero),
            new("wer", "Windows Error Reporting files", "Old error reports and their attachments.", Path.Combine(common, "Microsoft", "Windows", "WER", "ReportArchive"), CleanupRisk.Review, TimeSpan.FromDays(7)),
            new("minidump", "Blue screen minidumps", "Small dumps from past blue screens. Keep them if you are investigating a crash.", Path.Combine(win, "Minidump"), CleanupRisk.Review, TimeSpan.Zero),
        };
        // Only cache folders. Cookies, passwords, history and sessions are never touched.
        foreach (var (id, name, root) in new[]
        {
            ("chrome", "Google Chrome", Path.Combine(local, "Google", "Chrome", "User Data", "Default")),
            ("edge", "Microsoft Edge", Path.Combine(local, "Microsoft", "Edge", "User Data", "Default")),
        })
        {
            foreach (var sub in new[] { "Cache", "Code Cache", "GPUCache" })
                list.Add(new($"{id}-{sub.Replace(' ', '-').ToLowerInvariant()}", $"{name} {sub.ToLowerInvariant()}", "Cached web content. Sites reload it when needed. Does not include passwords, cookies or history.", Path.Combine(root, sub), CleanupRisk.Safe, TimeSpan.Zero));
        }
        string ff = Path.Combine(local, "Mozilla", "Firefox", "Profiles");
        if (Directory.Exists(ff))
            foreach (var profile in Directory.EnumerateDirectories(ff))
                list.Add(new($"firefox-{Path.GetFileName(profile)}", "Firefox cache", "Cached web content. Does not include passwords, cookies or history.", Path.Combine(profile, "cache2"), CleanupRisk.Safe, TimeSpan.Zero));
        return list;
    }

    // ----- Recycle Bin -----
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);

    public static (long Bytes, long Items)? QueryRecycleBin()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? (info.i64Size, info.i64NumItems) : null;
    }

    /// <summary>Empties the Recycle Bin without Windows' own confirmation dialog (NILCE confirms first). Returns the HRESULT.</summary>
    public static int EmptyRecycleBin() => SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4); // no confirmation, no progress UI, no sound
}
