using Nilce.Core.Models;

namespace Nilce.Core.Health;

/// <summary>One measurable input to a score. Score is null when the input could not be measured.</summary>
public sealed record ScoreCriterion(string Name, double Weight, double? Score, string Detail)
{
    public bool IsAvailable => Score.HasValue;
}

public sealed record ScoreResult(string Name, double? Score, double Coverage, IReadOnlyList<ScoreCriterion> Criteria)
{
    /// <summary>True when fewer than half of the weighted criteria could be measured.</summary>
    public bool LimitedData => Coverage < 0.5;
}

/// <summary>
/// Calculates the System Health and Performance scores from documented rules.
/// See docs/HEALTH_SCORE.md. Unavailable criteria are excluded from the weighted
/// average and reported, never filled in with assumed values.
/// </summary>
public static class HealthScoreCalculator
{
    public static ScoreResult CalculateHealth(LiveMetrics live, SystemStatus? status)
    {
        var criteria = new List<ScoreCriterion>
        {
            DiskHealth(status),
            SystemDriveSpace(live, 20),
            RealTimeProtection(status),
            SignatureAge(status),
            Firewall(status),
            RestartPending(status),
        };
        return Combine("System health", criteria);
    }

    public static ScoreResult CalculatePerformance(LiveMetrics live, SystemStatus? status, double? averageCpuPercent = null)
    {
        var criteria = new List<ScoreCriterion>
        {
            CpuLoad(averageCpuPercent ?? (live.CpuUsagePercent.IsAvailable ? live.CpuUsagePercent.Value : null)),
            MemoryPressure(live),
            SystemDriveSpace(live, 15),
            StartupLoad(status),
        };
        return Combine("Performance", criteria);
    }

    public static ScoreResult Combine(string name, IReadOnlyList<ScoreCriterion> criteria)
    {
        double totalWeight = criteria.Sum(c => c.Weight);
        var available = criteria.Where(c => c.IsAvailable).ToList();
        double availableWeight = available.Sum(c => c.Weight);
        if (availableWeight <= 0)
            return new ScoreResult(name, null, 0, criteria);
        double score = available.Sum(c => c.Weight * c.Score!.Value) / availableWeight;
        return new ScoreResult(name, Math.Round(score), availableWeight / totalWeight, criteria);
    }

    internal static ScoreCriterion DiskHealth(SystemStatus? status)
    {
        const string name = "Physical disk health";
        if (status is null || !status.PhysicalDisks.IsAvailable)
            return new(name, 25, null, status?.PhysicalDisks.UnavailableReason ?? "Not read yet");
        var disks = status.PhysicalDisks.Value.Where(d => d.Health != Models.DiskHealth.Unknown).ToList();
        if (disks.Count == 0)
            return new(name, 25, null, "Windows did not report a health state for any disk");
        if (disks.Any(d => d.Health == Models.DiskHealth.Unhealthy))
            return new(name, 25, 0, "At least one disk reports Unhealthy");
        if (disks.Any(d => d.Health == Models.DiskHealth.Warning))
            return new(name, 25, 40, "At least one disk reports Warning");
        return new(name, 25, 100, $"{disks.Count} disk(s) report Healthy");
    }

    internal static ScoreCriterion SystemDriveSpace(LiveMetrics live, double weight)
    {
        const string name = "System drive free space";
        if (!live.Drives.IsAvailable)
            return new(name, weight, null, live.Drives.UnavailableReason ?? "Unavailable");
        var sys = live.Drives.Value.FirstOrDefault(d => d.IsSystemDrive);
        if (sys is null)
            return new(name, weight, null, "System drive not found");
        double free = sys.FreePercent;
        double score = free >= 20 ? 100 : free >= 10 ? 70 : free >= 5 ? 35 : 0;
        return new(name, weight, score, $"{free:0.#}% free on {sys.Name}");
    }

    internal static ScoreCriterion RealTimeProtection(SystemStatus? status)
    {
        const string name = "Real-time malware protection";
        if (status is null || !status.Defender.IsAvailable || status.Defender.Value.RealTimeProtectionEnabled is null)
            return new(name, 20, null, status?.Defender.UnavailableReason ?? "Not read yet");
        bool on = status.Defender.Value.RealTimeProtectionEnabled.Value;
        return new(name, 20, on ? 100 : 0, on ? "Microsoft Defender real-time protection is on" : "Real-time protection is off");
    }

    internal static ScoreCriterion SignatureAge(SystemStatus? status)
    {
        const string name = "Malware definition age";
        if (status is null || !status.Defender.IsAvailable || status.Defender.Value.SignatureAgeDays is null)
            return new(name, 10, null, status?.Defender.UnavailableReason ?? "Not read yet");
        int days = status.Defender.Value.SignatureAgeDays.Value;
        double score = days <= 2 ? 100 : days <= 7 ? 60 : 20;
        return new(name, 10, score, $"Definitions are {days} day(s) old");
    }

    internal static ScoreCriterion Firewall(SystemStatus? status)
    {
        const string name = "Windows Firewall";
        if (status is null || !status.Firewall.IsAvailable)
            return new(name, 15, null, status?.Firewall.UnavailableReason ?? "Not read yet");
        int on = status.Firewall.Value.EnabledCount;
        double score = on == 3 ? 100 : on == 0 ? 0 : 50;
        return new(name, 15, score, $"{on} of 3 firewall profiles enabled");
    }

    internal static ScoreCriterion RestartPending(SystemStatus? status)
    {
        const string name = "Pending restart";
        if (status is null || !status.RestartPending.IsAvailable)
            return new(name, 10, null, status?.RestartPending.UnavailableReason ?? "Not read yet");
        bool pending = status.RestartPending.Value;
        return new(name, 10, pending ? 60 : 100, pending ? "Windows is waiting for a restart to finish updates" : "No restart pending");
    }

    internal static ScoreCriterion CpuLoad(double? cpu)
    {
        const string name = "CPU load";
        if (cpu is null) return new(name, 35, null, "CPU usage unavailable");
        double c = cpu.Value;
        double score = c < 50 ? 100 : c < 80 ? 70 : c < 95 ? 40 : 10;
        return new(name, 35, score, $"{c:0}% average CPU use");
    }

    internal static ScoreCriterion MemoryPressure(LiveMetrics live)
    {
        const string name = "Memory pressure";
        if (!live.Memory.IsAvailable) return new(name, 35, null, live.Memory.UnavailableReason ?? "Unavailable");
        double used = live.Memory.Value.UsedPercent;
        double score = used < 70 ? 100 : used < 85 ? 70 : used < 95 ? 40 : 10;
        return new(name, 35, score, $"{used:0}% of memory in use");
    }

    internal static ScoreCriterion StartupLoad(SystemStatus? status)
    {
        const string name = "Startup programs";
        if (status is null || !status.StartupItems.IsAvailable)
            return new(name, 15, null, status?.StartupItems.UnavailableReason ?? "Not read yet");
        int n = status.StartupItems.Value.Count;
        double score = n <= 10 ? 100 : n <= 20 ? 70 : n <= 35 ? 40 : 20;
        return new(name, 15, score, $"{n} programs start with Windows");
    }
}
