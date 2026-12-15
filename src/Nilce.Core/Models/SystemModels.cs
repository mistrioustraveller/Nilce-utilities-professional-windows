namespace Nilce.Core.Models;

public sealed record MemoryReading(ulong TotalBytes, ulong AvailableBytes)
{
    public ulong UsedBytes => TotalBytes - AvailableBytes;
    public double UsedPercent => TotalBytes == 0 ? 0 : UsedBytes * 100.0 / TotalBytes;
}

public sealed record LogicalDriveReading(string Name, string Label, string FileSystem, long TotalBytes, long FreeBytes, bool IsSystemDrive)
{
    public double FreePercent => TotalBytes <= 0 ? 0 : FreeBytes * 100.0 / TotalBytes;
    public double UsedPercent => 100.0 - FreePercent;
}

public enum DiskHealth { Healthy, Warning, Unhealthy, Unknown }

public sealed record PhysicalDiskReading(string Model, string MediaType, DiskHealth Health, string OperationalStatus, long SizeBytes);

public sealed record NetworkThroughput(double ReceivedBytesPerSecond, double SentBytesPerSecond, int ActiveAdapters);

public sealed record BatteryReading(bool Present, int? ChargePercent, bool OnAcPower, bool Charging);

public sealed record DefenderReading(
    bool? AntivirusEnabled,
    bool? RealTimeProtectionEnabled,
    int? SignatureAgeDays,
    DateTime? LastQuickScan,
    string? ProductVersion);

public sealed record FirewallReading(bool DomainEnabled, bool PrivateEnabled, bool PublicEnabled)
{
    public int EnabledCount => (DomainEnabled ? 1 : 0) + (PrivateEnabled ? 1 : 0) + (PublicEnabled ? 1 : 0);
}

public sealed record StartupItem(string Name, string Command, string Location);

public sealed record MachineInfo(string ComputerName, string OsDescription, string OsVersion, string ProcessorName, int LogicalProcessors, ulong TotalMemoryBytes);

/// <summary>Fast metrics, sampled every couple of seconds for the dashboard.</summary>
public sealed record LiveMetrics(
    DateTime SampledAt,
    Reading<double> CpuUsagePercent,
    Reading<double> GpuUsagePercent,
    Reading<MemoryReading> Memory,
    Reading<IReadOnlyList<LogicalDriveReading>> Drives,
    Reading<NetworkThroughput> Network,
    Reading<BatteryReading> Battery,
    Reading<TimeSpan> Uptime);

/// <summary>Slower status information, refreshed about once a minute.</summary>
public sealed record SystemStatus(
    DateTime ReadAt,
    Reading<double> CpuTemperatureC,
    Reading<IReadOnlyList<PhysicalDiskReading>> PhysicalDisks,
    Reading<DefenderReading> Defender,
    Reading<FirewallReading> Firewall,
    Reading<bool> InternetConnected,
    Reading<IReadOnlyList<StartupItem>> StartupItems,
    Reading<bool> RestartPending);
