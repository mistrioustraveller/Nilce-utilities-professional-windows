using Nilce.Core.Ai;
using Nilce.Core.Health;
using Nilce.Core.Scanning;
using Nilce.Core.Security;
using Nilce.Windows;
using Nilce.Windows.Modules;

namespace Nilce.App.Infrastructure;

/// <summary>Results shared between modules (the AI assistant uses them as its only source of facts).</summary>
public static class AppState
{
    private static WindowsSystemProbe? _probe;
    public static WindowsSystemProbe Probe => _probe ??= CreateProbe();
    private static WindowsSystemProbe CreateProbe() { var p = new WindowsSystemProbe(); p.SampleLive(); return p; }

    public static ScanResult? LastScan { get; set; }
    public static double? Health { get; set; }
    public static double? Performance { get; set; }
    public static IReadOnlyList<SuspicionResult> Suspicious { get; set; } = Array.Empty<SuspicionResult>();

    /// <summary>Raised with an allowlisted action id such as "nav:repair" or "scan".</summary>
    public static event Action<string>? ActionRequested;
    public static void Request(string actionId) => ActionRequested?.Invoke(actionId);

    public static async Task<AssistantContext> BuildContextAsync()
    {
        var live = await Task.Run(() => Probe.SampleLive());
        var status = await Probe.ReadStatusAsync(CancellationToken.None);
        var procs = await Task.Run(() => new ProcessSampler().Sample());
        var h = HealthScoreCalculator.CalculateHealth(live, status);
        var p = HealthScoreCalculator.CalculatePerformance(live, status);
        return new AssistantContext
        {
            Machine = Probe.GetMachineInfo(), Live = live, Status = status, LastScan = LastScan, Suspicious = Suspicious,
            Health = Health ?? h.Score, Performance = Performance ?? p.Score,
            TopProcesses = procs.OrderByDescending(x => x.WorkingSetBytes).Take(8).Select(x => new ProcessUse(x.Name, x.CpuPercent, x.WorkingSetBytes / 1048576.0)).ToList(),
        };
    }
}
