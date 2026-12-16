using System.Globalization;

namespace Nilce.Core.Ai;

public sealed record PerfInput(
    string CpuName, int Cores, int Threads, double? MaxMhz, double? CurrentMhz,
    IReadOnlyList<double> CpuLoadSamples, double? ThroughputMBps, double? PreviousThroughputMBps,
    double? RamUsedPercent, string? PowerPlan, bool PowerPlanIsHighPerformance, bool PowerPlanIsPowerSaver,
    int? StartupCount, IReadOnlyList<ProcessUse> TopCpu);

/// <param name="Level">Critical, Attention, Can improve or Good (same words as Deep Scan cards).</param>
/// <param name="ActionId">opt:cpu, opt:ram or a nav: id; null when only advice applies.</param>
public sealed record PerfFinding(string Level, string Title, string Detail, string Fix, string? ActionId)
{
    public string ActionLabel => ActionId switch { "opt:cpu" => "Optimize CPU", "opt:ram" => "Optimize RAM", null => "", _ => "Open tool" };
    public string Glyph => Level switch { "Critical" => "", "Attention" => "", "Can improve" => "", _ => "" };
}

public sealed record PerfReport(double? Score, IReadOnlyList<PerfFinding> Findings, string Summary, string Facts);

/// <summary>
/// The AI performance analyst for the processor and the PC. It is a transparent local rule engine over real measurements
/// (load samples, a fixed CPU throughput test, the power plan, memory, startup items); an optional local Ollama model can
/// then explain the result in plain language. Anything not measured is left out, never guessed.
/// </summary>
public static class PerfAnalyst
{
    public static PerfReport Analyze(PerfInput i)
    {
        var f = new List<PerfFinding>();
        double? avg = i.CpuLoadSamples.Count > 0 ? i.CpuLoadSamples.Average() : null;
        double? peak = i.CpuLoadSamples.Count > 0 ? i.CpuLoadSamples.Max() : null;
        double score = 100;

        if (avg is { } a)
        {
            if (a >= 85) { score -= 30; f.Add(new("Critical", $"The processor is saturated ({a:0}% average)", $"Over the measurement window the processor stayed at {a:0}% on average (peak {peak:0}%). Programs will feel slow.", "Close or end the heaviest program below, or let it finish. If nothing obvious is running, run a Deep Scan to look for malware.", "nav:processes")); }
            else if (a >= 60) { score -= 15; f.Add(new("Attention", $"The processor is busy ({a:0}% average)", $"Average {a:0}%, peak {peak:0}% while this analysis ran.", "Check Process Manager for what is using it.", "nav:processes")); }
            else f.Add(new("Good", $"Processor load is healthy ({a:0}% average)", $"Average {a:0}%, peak {peak:0}% during the measurement.", "Nothing to do.", null));
        }
        var top = i.TopCpu.Where(p => p.CpuPercent >= 20).OrderByDescending(p => p.CpuPercent).FirstOrDefault();
        if (top is not null)
            f.Add(new("Attention", $"{top.Name} is using {top.CpuPercent:0}% of the processor", "It is the heaviest program in the measurement window.", "If you are not using it, close it from Process Manager. Protected Windows processes are never ended.", "nav:processes"));

        if (i.ThroughputMBps is { } t)
        {
            if (i.PreviousThroughputMBps is { } prev && prev > 0)
            {
                double change = (t - prev) / prev * 100;
                if (change <= -15) { score -= 15; f.Add(new("Attention", $"The processor is {Math.Abs(change):0}% slower than your last test", $"Fixed workload: {t:0} MB/s now against {prev:0} MB/s before. Background load, heat or a power-saving plan can cause this.", "Close heavy programs and retest, or apply Optimize CPU.", "opt:cpu")); }
                else if (change >= 10) f.Add(new("Good", $"The processor is {change:0}% faster than your last test", $"{t:0} MB/s now against {prev:0} MB/s before.", "Nothing to do.", null));
            }
            f.Add(new("Good", $"Processor throughput: {t:0} MB/s ({t / Math.Max(1, i.Threads):0} MB/s per thread)", "A fixed, repeatable SHA-256 workload across all threads. Use it to compare this computer with itself over time, not with other computers.", "Nothing to do.", null));
        }

        if (i.MaxMhz is { } max && i.CurrentMhz is { } cur && max > 0 && cur < 0.6 * max)
        {
            score -= 10;
            f.Add(new("Can improve", $"The processor reports {cur:0} MHz of {max:0} MHz", "This is the clock speed Windows reports right after the test. A low value points to a power-saving plan or thermal limiting. Some processors also report this value unreliably.", "Try the High performance plan with Optimize CPU; on a laptop, plug in the charger and clean the vents.", "opt:cpu"));
        }

        if (i.PowerPlanIsPowerSaver) { score -= 15; f.Add(new("Attention", "The Power saver plan limits processor speed", $"Active plan: {i.PowerPlan}.", "Switch to a higher plan. NILCE can do this and undo it.", "opt:cpu")); }
        else if (!i.PowerPlanIsHighPerformance && i.PowerPlan is not null)
            f.Add(new("Can improve", $"Power plan: {i.PowerPlan}", "High performance can raise sustained speed at the cost of more power and heat.", "Optimize CPU measures before and after and can be undone.", "opt:cpu"));

        if (i.RamUsedPercent is { } r)
        {
            if (r >= 85) { score -= 15; f.Add(new("Attention", $"Memory is {r:0}% used", "When memory runs out Windows uses the slower disk, which makes everything lag.", "Trim background memory now; if this is constant, more RAM is the real fix.", "opt:ram")); }
            else if (r >= 70) { score -= 7; f.Add(new("Can improve", $"Memory is {r:0}% used", "Getting full under load.", "Trim background memory or close unused programs.", "opt:ram")); }
        }
        if (i.StartupCount is { } s && s >= 10)
        { score -= 5; f.Add(new("Can improve", $"{s} programs start with Windows", "Each one adds boot time and background processor use.", "Disable the ones you do not need; you can enable them again.", "nav:startup")); }

        double? final = avg is null && i.ThroughputMBps is null ? null : Math.Clamp(score, 0, 100);
        var ordered = f.OrderBy(x => x.Level switch { "Critical" => 0, "Attention" => 1, "Can improve" => 2, _ => 3 }).ToList();
        int problems = ordered.Count(x => x.Level != "Good");
        string summary = problems == 0
            ? "Your processor and system look healthy. Nothing needs optimising right now."
            : $"{problems} thing{(problems == 1 ? "" : "s")} can be improved. Each has a one-click fix that measures before and after.";
        var ci = CultureInfo.InvariantCulture;
        string facts = $"Processor: {i.CpuName}, {i.Cores} cores, {i.Threads} threads. Average load {(avg is null ? "unavailable" : avg.Value.ToString("0", ci) + "%")}. " +
                       $"Throughput {(i.ThroughputMBps is null ? "unavailable" : i.ThroughputMBps.Value.ToString("0", ci) + " MB/s")}. Power plan {i.PowerPlan ?? "unavailable"}. " +
                       $"Memory used {(i.RamUsedPercent is null ? "unavailable" : i.RamUsedPercent.Value.ToString("0", ci) + "%")}. " +
                       "Findings: " + string.Join(" | ", ordered.Select(x => $"{x.Level}: {x.Title}"));
        return new PerfReport(final, ordered, summary, facts);
    }
}
