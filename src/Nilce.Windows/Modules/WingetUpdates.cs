using System.Runtime.Versioning;
using Nilce.Core.Repair;
using Nilce.Core.Updates;

namespace Nilce.Windows.Modules;

/// <summary>Lists and installs app updates through the Windows Package Manager (winget). Nothing is installed without the user's click.</summary>
[SupportedOSPlatform("windows")]
public static class WingetUpdates
{
    private static string? WingetPath()
    {
        string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
        return File.Exists(p) ? p : null;
    }

    public static bool IsAvailable => WingetPath() is not null;

    public static async Task<(bool Ok, IReadOnlyList<AppUpdate> Updates, string Note)> ListAsync(CancellationToken ct)
    {
        string? path = WingetPath();
        if (path is null) return (false, Array.Empty<AppUpdate>(), "Windows Package Manager (winget) is not installed on this computer. It comes with Windows 11 and recent Windows 10 through the App Installer from Microsoft Store.");
        var r = await new ProcessRunner().RunAbsoluteAsync(path, "upgrade --include-unknown --accept-source-agreements --disable-interactivity", TimeSpan.FromMinutes(3), null, ct).ConfigureAwait(false);
        if (r.TimedOut) return (false, Array.Empty<AppUpdate>(), "winget did not answer in time.");
        var list = WingetParser.ParseUpgradeTable(r.Output);
        return (true, list, list.Count == 0 ? "winget reports that everything it manages is up to date." : $"{list.Count} update(s) available.");
    }

    public static async Task<RepairRunResult?> UpdateAsync(string id, CancellationToken ct)
    {
        string? path = WingetPath();
        if (path is null || !WingetParser.IsSafeId(id)) return null;
        return await new ProcessRunner().RunAbsoluteAsync(path, $"upgrade --id {id} --exact --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", TimeSpan.FromMinutes(20), null, ct).ConfigureAwait(false);
    }
}
