using Nilce.Core.Models;
using Nilce.Core.Scanning;
using Xunit;

namespace Nilce.Core.Tests;

public class EvaluatorTests
{
    private const long Gb = 1024L * 1024 * 1024;

    [Theory]
    [InlineData(500, 3, Severity.Critical)]
    [InlineData(500, 40, Severity.AttentionRequired)]
    [InlineData(500, 60, Severity.OptimizationAvailable)]
    [InlineData(500, 250, Severity.Healthy)]
    public void FreeSpace_thresholds(long totalGb, long freeGb, Severity expected)
    {
        var d = new LogicalDriveReading("C:", "", "NTFS", totalGb * Gb, freeGb * Gb, true);
        Assert.Equal(expected, Evaluators.FreeSpace(d).Severity);
    }

    [Fact]
    public void Disabled_realtime_protection_is_critical()
        => Assert.Contains(Evaluators.Defender(new DefenderReading(true, false, 1, null, null)), f => f.Severity == Severity.Critical);

    [Fact]
    public void Old_definitions_need_attention()
        => Assert.Contains(Evaluators.Defender(new DefenderReading(true, true, 12, null, null)), f => f.Severity == Severity.AttentionRequired);

    [Fact]
    public void Unknown_disk_health_is_unknown_not_healthy()
        => Assert.Equal(Severity.Unknown, Evaluators.Disk(new PhysicalDiskReading("d", "SSD", DiskHealth.Unknown, "?", 1)).Severity);

    [Fact]
    public void Unexpected_shutdowns_need_attention()
        => Assert.Equal(Severity.AttentionRequired, Evaluators.SystemErrors(0, 3, 2, "").Severity);

    [Fact]
    public void Firewall_fully_off_is_critical()
        => Assert.Equal(Severity.Critical, Evaluators.Firewall(new FirewallReading(false, false, false)).Severity);
}
