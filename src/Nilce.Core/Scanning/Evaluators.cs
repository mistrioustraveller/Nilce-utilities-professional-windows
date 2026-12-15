using Nilce.Core.Models;

namespace Nilce.Core.Scanning;

/// <summary>Pure threshold rules used by the Windows checks. Kept here so they can be unit tested.</summary>
public static class Evaluators
{
    public const double Gb = 1024.0 * 1024 * 1024;

    public static Finding FreeSpace(LogicalDriveReading d)
    {
        string detail = $"{d.FreeBytes / Gb:0.0} GB free of {d.TotalBytes / Gb:0.0} GB ({d.FreePercent:0.#}%).";
        if (d.FreePercent < 5 || d.FreeBytes < 2 * Gb)
            return new("storage.space", ScanCategory.Storage, Severity.Critical, $"Drive {d.Name} is almost full", detail,
                "Free space now: run Junk Cleanup, empty the Recycle Bin, or move large files to another drive.");
        if (d.FreePercent < 10)
            return new("storage.space", ScanCategory.Storage, Severity.AttentionRequired, $"Drive {d.Name} is low on space", detail,
                "Windows needs free space for updates and virtual memory. Remove unneeded files.");
        if (d.FreePercent < 20)
            return new("storage.space", ScanCategory.Storage, Severity.OptimizationAvailable, $"Drive {d.Name} is getting full", detail,
                "Consider cleaning temporary files.");
        return new("storage.space", ScanCategory.Storage, Severity.Healthy, $"Drive {d.Name} has enough free space", detail);
    }

    public static Finding Disk(PhysicalDiskReading d) => d.Health switch
    {
        DiskHealth.Unhealthy => new("hardware.disk", ScanCategory.Hardware, Severity.Critical, $"{d.Model} reports Unhealthy",
            $"Windows reports this {d.MediaType} as Unhealthy ({d.OperationalStatus}).", "Back up your files immediately and plan to replace this disk."),
        DiskHealth.Warning => new("hardware.disk", ScanCategory.Hardware, Severity.AttentionRequired, $"{d.Model} reports a warning",
            $"Windows reports this {d.MediaType} health as Warning ({d.OperationalStatus}).", "Back up your files and monitor the disk."),
        DiskHealth.Healthy => new("hardware.disk", ScanCategory.Hardware, Severity.Healthy, $"{d.Model} is healthy",
            $"Windows reports this {d.MediaType} as Healthy."),
        _ => new("hardware.disk", ScanCategory.Hardware, Severity.Unknown, $"{d.Model}: health unknown",
            "Windows did not report a health state for this disk."),
    };

    public static Finding Memory(MemoryReading m)
    {
        string detail = $"{m.UsedBytes / Gb:0.0} GB of {m.TotalBytes / Gb:0.0} GB in use ({m.UsedPercent:0}%).";
        if (m.UsedPercent >= 95)
            return new("memory.pressure", ScanCategory.Memory, Severity.Critical, "Memory is nearly exhausted", detail,
                "Close programs you are not using. See Process Manager for the largest users.");
        if (m.UsedPercent >= 85)
            return new("memory.pressure", ScanCategory.Memory, Severity.AttentionRequired, "Memory pressure is high", detail,
                "Close unused programs or browser tabs.");
        return new("memory.pressure", ScanCategory.Memory, Severity.Healthy, "Memory use is normal", detail);
    }

    public static IEnumerable<Finding> Defender(DefenderReading d)
    {
        if (d.RealTimeProtectionEnabled == false)
            yield return new("security.realtime", ScanCategory.Security, Severity.Critical, "Real-time protection is off",
                "Microsoft Defender real-time protection is disabled.",
                "Turn it back on in Windows Security > Virus & threat protection, unless another antivirus is installed.");
        else if (d.RealTimeProtectionEnabled == true)
            yield return new("security.realtime", ScanCategory.Security, Severity.Healthy, "Real-time protection is on",
                "Microsoft Defender real-time protection is enabled.");

        if (d.SignatureAgeDays is int age)
        {
            if (age > 7)
                yield return new("security.signatures", ScanCategory.Security, Severity.AttentionRequired, "Malware definitions are out of date",
                    $"Definitions are {age} days old.", "Run Windows Update or update definitions in Windows Security.");
            else if (age > 2)
                yield return new("security.signatures", ScanCategory.Security, Severity.OptimizationAvailable, "Malware definitions are a few days old",
                    $"Definitions are {age} days old.", "Check for updates in Windows Security.");
            else
                yield return new("security.signatures", ScanCategory.Security, Severity.Healthy, "Malware definitions are current",
                    $"Definitions are {age} day(s) old.");
        }
    }

    public static Finding Firewall(FirewallReading f) => f.EnabledCount switch
    {
        3 => new("security.firewall", ScanCategory.Security, Severity.Healthy, "Windows Firewall is on", "Domain, private and public profiles are enabled."),
        0 => new("security.firewall", ScanCategory.Security, Severity.Critical, "Windows Firewall is off",
            "All firewall profiles are disabled.", "Turn on Windows Firewall in Windows Security > Firewall & network protection."),
        _ => new("security.firewall", ScanCategory.Security, Severity.AttentionRequired, "Windows Firewall is partly off",
            $"Domain: {OnOff(f.DomainEnabled)}, Private: {OnOff(f.PrivateEnabled)}, Public: {OnOff(f.PublicEnabled)}.",
            "Enable every firewall profile unless your administrator requires otherwise."),
    };

    public static Finding StartupCount(int count)
    {
        if (count > 20)
            return new("performance.startup", ScanCategory.Applications, Severity.OptimizationAvailable, $"{count} programs start with Windows",
                "Many startup programs slow down sign-in and use memory in the background.", "Review them in Startup Manager.");
        return new("performance.startup", ScanCategory.Applications, Severity.Healthy, $"{count} programs start with Windows",
            "The number of startup programs is reasonable.");
    }

    public static Finding TempFiles(long bytes, int files)
    {
        string detail = $"{bytes / Gb * 1024:0} MB in {files:N0} temporary files.";
        if (bytes > 1 * Gb)
            return new("storage.temp", ScanCategory.Storage, Severity.OptimizationAvailable, "Temporary files can be cleaned", detail,
                "Junk Cleanup can remove these safely.");
        if (bytes > 200 * 1024 * 1024)
            return new("storage.temp", ScanCategory.Storage, Severity.Information, "Some temporary files found", detail);
        return new("storage.temp", ScanCategory.Storage, Severity.Healthy, "Temporary files are minimal", detail);
    }

    public static Finding SystemErrors(int critical, int errors, int unexpectedShutdowns, string topSources)
    {
        string detail = $"Last 7 days: {critical} critical and {errors} error events in the System log; {unexpectedShutdowns} unexpected shutdown(s).";
        if (!string.IsNullOrEmpty(topSources)) detail += $" Most frequent sources: {topSources}.";
        if (unexpectedShutdowns > 0 || critical > 0)
            return new("stability.events", ScanCategory.Stability, Severity.AttentionRequired, "Critical system events found", detail,
                "Unexpected shutdowns can come from power loss, overheating, drivers or hardware faults. Check the Reports for details.");
        if (errors > 50)
            return new("stability.events", ScanCategory.Stability, Severity.Information, "Frequent system errors logged", detail);
        return new("stability.events", ScanCategory.Stability, Severity.Healthy, "No critical system events", detail);
    }

    public static Finding AppCrashes(int crashes, string topApps)
    {
        if (crashes == 0)
            return new("stability.crashes", ScanCategory.Stability, Severity.Healthy, "No application crashes", "No application crashes were logged in the last 7 days.");
        var sev = crashes >= 10 ? Severity.AttentionRequired : Severity.Information;
        return new("stability.crashes", ScanCategory.Stability, sev, $"{crashes} application crash(es) in the last 7 days",
            $"Crashing programs: {topApps}.", "Update or reinstall the programs that crash most often.");
    }

    public static Finding Uptime(TimeSpan uptime, bool restartPending)
    {
        if (restartPending)
            return new("os.restart", ScanCategory.OperatingSystem, Severity.AttentionRequired, "A restart is pending",
                "Windows has updates or changes waiting for a restart.", "Restart your computer when convenient.");
        if (uptime > TimeSpan.FromDays(14))
            return new("os.restart", ScanCategory.OperatingSystem, Severity.Information, $"Not restarted for {uptime.Days} days",
                "Long uptimes are not a problem by themselves, but a restart clears stuck processes and applies updates.");
        return new("os.restart", ScanCategory.OperatingSystem, Severity.Healthy, "No restart needed", $"Up for {uptime.Days} day(s) {uptime.Hours} hour(s).");
    }

    private static string OnOff(bool b) => b ? "on" : "off";
}
