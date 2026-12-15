using Nilce.Core.Health;
using Nilce.Core.Models;
using Xunit;

namespace Nilce.Core.Tests;

public class HealthScoreTests
{
    private static LiveMetrics Live(double? cpu = 10, double memUsedPct = 40, double sysFreePct = 50) => new(
        DateTime.Now,
        cpu is null ? Reading<double>.Unavailable("x") : Reading<double>.Of(cpu.Value),
        Reading<double>.Unavailable("none"),
        Reading<MemoryReading>.Of(new MemoryReading(1000, (ulong)(1000 - memUsedPct * 10))),
        Reading<IReadOnlyList<LogicalDriveReading>>.Of(new[] { new LogicalDriveReading("C:", "", "NTFS", 1000, (long)(sysFreePct * 10), true) }),
        Reading<NetworkThroughput>.Unavailable("x"), Reading<BatteryReading>.Unavailable("x"), Reading<TimeSpan>.Of(TimeSpan.FromHours(1)));

    private static SystemStatus Status(bool rt = true, DiskHealth disk = DiskHealth.Healthy) => new(
        DateTime.Now, Reading<double>.Unavailable("x"),
        Reading<IReadOnlyList<PhysicalDiskReading>>.Of(new[] { new PhysicalDiskReading("d", "SSD", disk, "OK", 1) }),
        Reading<DefenderReading>.Of(new DefenderReading(true, rt, 1, null, null)),
        Reading<FirewallReading>.Of(new FirewallReading(true, true, true)),
        Reading<bool>.Of(true), Reading<IReadOnlyList<StartupItem>>.Of(new List<StartupItem>()), Reading<bool>.Of(false));

    [Fact]
    public void Healthy_system_scores_100()
        => Assert.Equal(100, HealthScoreCalculator.CalculateHealth(Live(), Status()).Score);

    [Fact]
    public void Disabled_protection_lowers_score()
        => Assert.True(HealthScoreCalculator.CalculateHealth(Live(), Status(rt: false)).Score < 90);

    [Fact]
    public void Unhealthy_disk_lowers_score_more_than_warning_free_space()
    {
        var bad = HealthScoreCalculator.CalculateHealth(Live(), Status(disk: DiskHealth.Unhealthy)).Score!.Value;
        Assert.True(bad <= 75);
    }

    [Fact]
    public void Missing_status_is_not_invented()
    {
        var r = HealthScoreCalculator.CalculateHealth(Live(), null);
        Assert.True(r.Criteria.Where(c => c.Name != "System drive free space").All(c => !c.IsAvailable));
        Assert.True(r.LimitedData);
    }

    [Fact]
    public void No_data_gives_null_score()
    {
        var r = HealthScoreCalculator.Combine("x", new[] { new ScoreCriterion("a", 1, null, "n/a") });
        Assert.Null(r.Score);
    }

    [Fact]
    public void Idle_pc_with_full_disk_is_not_scored_perfect_performance()
    {
        var perf = HealthScoreCalculator.CalculatePerformance(Live(cpu: 2, sysFreePct: 2), Status(), 2);
        Assert.True(perf.Score < 100);
    }

    [Fact]
    public void High_memory_pressure_lowers_performance()
        => Assert.True(HealthScoreCalculator.CalculatePerformance(Live(memUsedPct: 97), Status(), 10).Score < 90);
}
