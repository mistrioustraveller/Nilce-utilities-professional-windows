using System.Management;
using System.Runtime.Versioning;
using Nilce.Core.Ai;

namespace Nilce.Windows.Modules;

/// <summary>Measures the processor for the AI Performance Lab: load samples, a fixed throughput test, clock speed and power plan.</summary>
[SupportedOSPlatform("windows")]
public static class PerfProbe
{
    public static async Task<PerfInput> MeasureAsync(AssistantContext ctx, double? previousThroughput, IProgress<string>? note, CancellationToken ct)
    {
        var sampler = new ProcessSampler();
        sampler.Sample();
        var samples = new List<double>();
        var perProcess = new Dictionary<string, List<double>>();
        for (int s = 1; s <= 6; s++)
        {
            note?.Report($"Sampling processor load ({s}/6)...");
            await Task.Delay(1000, ct).ConfigureAwait(false);
            var rows = (await Task.Run(sampler.Sample, ct).ConfigureAwait(false)).Where(r => r.Id != Environment.ProcessId).ToList(); // NILCE's own sampling is not a finding
            samples.Add(Math.Min(100, rows.Where(r => !r.Name.Equals("Idle", StringComparison.OrdinalIgnoreCase)).Sum(r => r.CpuPercent)));
            foreach (var r in rows.Where(r => r.CpuPercent > 0 && !r.Name.Equals("Idle", StringComparison.OrdinalIgnoreCase)))
            {
                if (!perProcess.TryGetValue(r.Name, out var l)) perProcess[r.Name] = l = new();
                l.Add(r.CpuPercent);
            }
        }
        var top = perProcess.Select(kv => new ProcessUse(kv.Key, kv.Value.Sum() / 6.0, 0)).OrderByDescending(p => p.CpuPercent).Take(5).ToList();

        note?.Report("Running the fixed processor throughput test (3 seconds)...");
        double throughput = await Task.Run(() => PowerPlans.MeasureCpuThroughputMBps(TimeSpan.FromSeconds(3)), ct).ConfigureAwait(false);

        string name = ctx.Machine?.ProcessorName ?? "Unavailable";
        int cores = Environment.ProcessorCount, threads = Environment.ProcessorCount;
        double? max = null, cur = null;
        try
        {
            using var q = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, CurrentClockSpeed FROM Win32_Processor");
            foreach (ManagementBaseObject m in q.Get())
            {
                name = m["Name"]?.ToString()?.Trim() ?? name;
                cores = Convert.ToInt32(m["NumberOfCores"] ?? cores);
                threads = Convert.ToInt32(m["NumberOfLogicalProcessors"] ?? threads);
                max = Convert.ToDouble(m["MaxClockSpeed"] ?? 0);
                cur = Convert.ToDouble(m["CurrentClockSpeed"] ?? 0);
                break;
            }
        }
        catch (Exception) { /* WMI unavailable: leave the clock readings out */ }
        if (max is 0) max = null;
        if (cur is 0) cur = null;

        var plans = PowerPlans.List();
        var active = plans.FirstOrDefault(p => p.Active);
        return new PerfInput(name, cores, threads, max, cur, samples, throughput, previousThroughput,
            ctx.Live?.Memory.IsAvailable == true ? ctx.Live.Memory.Value.UsedPercent : null,
            active?.Name, active?.Id == PowerPlans.HighPerformance, active?.Id == PowerPlans.PowerSaver,
            ctx.Status?.StartupItems.IsAvailable == true ? ctx.Status.StartupItems.Value.Count : null, top);
    }
}
