using System.Management;
using System.Runtime.Versioning;

namespace Nilce.Windows.Modules;

public sealed record ThreatRecord(DateTime? DetectedAt, string Name, string Resources, bool Active);

[SupportedOSPlatform("windows")]
public static class DefenderActions
{
    /// <summary>Finds MpCmdRun.exe, preferring the newest platform folder Windows keeps current.</summary>
    public static string? FindMpCmdRun()
    {
        string platform = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows Defender", "Platform");
        if (Directory.Exists(platform))
        {
            var newest = Directory.EnumerateDirectories(platform).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                .Select(d => Path.Combine(d, "MpCmdRun.exe")).FirstOrDefault(File.Exists);
            if (newest is not null) return newest;
        }
        string classic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
        return File.Exists(classic) ? classic : null;
    }

    public static IReadOnlyList<ThreatRecord> ThreatHistory()
    {
        var list = new List<ThreatRecord>();
        try
        {
            using var s = new ManagementObjectSearcher(@"root\Microsoft\Windows\Defender", "SELECT ThreatID, InitialDetectionTime, ProcessName, Resources, IsActive FROM MSFT_MpThreatDetection");
            foreach (ManagementObject m in s.Get())
                using (m)
                {
                    DateTime? when = null;
                    try { if (m["InitialDetectionTime"] is string d) when = ManagementDateTimeConverter.ToDateTime(d); } catch { }
                    string res = m["Resources"] is string[] r ? string.Join("; ", r) : "";
                    string name = $"Threat {m["ThreatID"]}";
                    try
                    {
                        using var t = new ManagementObjectSearcher(@"root\Microsoft\Windows\Defender", $"SELECT ThreatName FROM MSFT_MpThreat WHERE ThreatID = {m["ThreatID"]}");
                        foreach (ManagementObject tm in t.Get()) using (tm) name = tm["ThreatName"]?.ToString() ?? name;
                    }
                    catch { }
                    list.Add(new ThreatRecord(when, name, res, m["IsActive"] as bool? ?? false));
                }
        }
        catch (Exception) { /* Defender WMI provider not available: caller shows "unavailable" via empty list plus status */ }
        return list.OrderByDescending(t => t.DetectedAt).ToList();
    }
}
