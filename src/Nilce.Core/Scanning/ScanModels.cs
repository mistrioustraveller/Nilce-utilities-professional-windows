namespace Nilce.Core.Scanning;

/// <summary>Result classification required by the NILCE specification.</summary>
public enum Severity
{
    Healthy = 0,
    Information = 1,
    OptimizationAvailable = 2,
    AttentionRequired = 3,
    Critical = 4,
    Unknown = 5,
}

public enum ScanCategory { Hardware, Storage, Memory, Security, OperatingSystem, Stability, Network, Applications }

public enum ScanMode { Quick, Complete, Custom }

public sealed record Finding(
    string CheckId,
    ScanCategory Category,
    Severity Severity,
    string Title,
    string Detail,
    string? Recommendation = null);

public sealed record ScanProgress(int CompletedChecks, int TotalChecks, string CurrentOperation, TimeSpan Elapsed, int FindingCount)
{
    public double Percent => TotalChecks == 0 ? 100 : CompletedChecks * 100.0 / TotalChecks;
}

public sealed record ScanResult(
    ScanMode Mode,
    DateTime StartedAt,
    TimeSpan Duration,
    bool WasCancelled,
    int ChecksCompleted,
    int ChecksTotal,
    IReadOnlyList<Finding> Findings)
{
    public int Count(Severity s) => Findings.Count(f => f.Severity == s);

    /// <summary>Findings sorted with the most urgent first; used for repair recommendations.</summary>
    public IReadOnlyList<Finding> Prioritized =>
        Findings.OrderBy(f => f.Severity switch
        {
            Severity.Critical => 0,
            Severity.AttentionRequired => 1,
            Severity.OptimizationAvailable => 2,
            Severity.Unknown => 3,
            Severity.Information => 4,
            _ => 5,
        }).ToList();
}

/// <summary>A single diagnostic check. Checks must only report what they actually measured.</summary>
public interface IScanCheck
{
    string Id { get; }
    string DisplayName { get; }
    ScanCategory Category { get; }
    Task<IReadOnlyList<Finding>> RunAsync(CancellationToken cancellationToken);
}
