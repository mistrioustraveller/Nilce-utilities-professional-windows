using System.Diagnostics;
using System.Runtime.Versioning;
using Nilce.Core.Cleanup;
using Nilce.Core.Optimize;
using Nilce.Core.Processes;
using Nilce.Core.Repair;

namespace Nilce.Windows.Modules;

/// <summary>
/// Real optimisation actions. Each one measures before and after and reports exactly what changed, including "no measurable change".
/// </summary>
[SupportedOSPlatform("windows")]
public static class Optimizer
{
    private static ulong AvailableBytes()
    {
        var m = new NativeMethods.MEMORYSTATUSEX();
        return NativeMethods.GlobalMemoryStatusEx(m) ? m.ullAvailPhys : 0;
    }

    /// <summary>Asks Windows to trim the working set of background programs so unused pages return to the free pool. Programs keep running.</summary>
    public static async Task<OptimizeStep> OptimizeRamAsync(CancellationToken ct)
    {
        long before = (long)AvailableBytes();
        int trimmed = 0, refused = 0;
        await Task.Run(() =>
        {
            foreach (var p in Process.GetProcesses())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (p.Id == Environment.ProcessId || ProcessRules.IsProtected(p.ProcessName, p.Id)) continue;
                    IntPtr h = NativeProcess.OpenProcess(0x0100 | 0x0400, false, p.Id); // SET_QUOTA | QUERY_INFORMATION
                    if (h == IntPtr.Zero) { refused++; continue; }
                    try { if (NativeProcess.EmptyWorkingSet(h)) trimmed++; else refused++; } finally { NativeProcess.CloseHandle(h); }
                }
                catch (Exception) { refused++; }
                finally { p.Dispose(); }
            }
        }, ct).ConfigureAwait(false);
        await Task.Delay(1500, ct).ConfigureAwait(false);
        long after = (long)AvailableBytes();
        long delta = after - before;
        string result = delta > 20L * 1048576
            ? $"Freed about {OptimizeAssess.Mb(delta)} of memory from {trimmed} programs. Windows gives pages back on demand, so programs may reload some of it."
            : $"No meaningful change ({OptimizeAssess.Mb(delta)}); memory was already in good shape. {trimmed} programs checked.";
        return new OptimizeStep("RAM", "Trim background program memory", $"{OptimizeAssess.Mb(before)} available", $"{OptimizeAssess.Mb(after)} available", result, trimmed > 0);
    }

    /// <summary>Measures CPU throughput, switches to a higher-performance power plan if one exists, measures again. Reversible.</summary>
    public static async Task<OptimizeStep> OptimizeCpuAsync(CancellationToken ct)
    {
        double before = await Task.Run(() => PowerPlans.MeasureCpuThroughputMBps(TimeSpan.FromSeconds(3)), ct).ConfigureAwait(false);
        var plans = PowerPlans.List();
        var active = plans.FirstOrDefault(p => p.Active);
        var target = plans.FirstOrDefault(p => p.Id == PowerPlans.HighPerformance);
        string startupNote = $" {StartupManager.List().Count(s => s.Enabled)} programs start with Windows; disabling unneeded ones in Startup Manager lowers CPU load at boot.";
        if (target is null || active is null || target.Active)
            return new OptimizeStep("CPU", "Power plan for performance", $"{before:0} MB/s", $"{before:0} MB/s",
                (active?.Name == target?.Name && target is not null ? "The High performance plan is already active." : "No High performance plan exists on this computer, so the plan was left unchanged.") + startupNote, true);
        string? err = PowerPlans.Activate(target.Id);
        if (err is not null) return new OptimizeStep("CPU", "Power plan for performance", $"{before:0} MB/s", "unchanged", "Could not change the power plan: " + err, false);
        await Task.Delay(1500, ct).ConfigureAwait(false);
        double after = await Task.Run(() => PowerPlans.MeasureCpuThroughputMBps(TimeSpan.FromSeconds(3)), ct).ConfigureAwait(false);
        double pct = before > 0 ? (after - before) / before * 100 : 0;
        var prev = active.Id;
        return new OptimizeStep("CPU", $"Switched {active.Name} -> {target.Name}", $"{before:0} MB/s", $"{after:0} MB/s",
            $"Measured change: {pct:+0.0;-0.0}%. Higher performance uses more power; use Undo to go back." + startupNote, true, () => PowerPlans.Activate(prev));
    }

    /// <summary>Runs Windows' own storage optimiser on each fixed drive: TRIM on SSDs, defragmentation on hard disks.</summary>
    public static async Task<IReadOnlyList<OptimizeStep>> OptimizeDisksAsync(IProgress<string>? note, CancellationToken ct)
    {
        var steps = new List<OptimizeStep>();
        var runner = new ProcessRunner();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady && d.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase)))
        {
            string drive = d.Name.TrimEnd('\\');
            note?.Report($"Optimising {drive} ...");
            long freeBefore = d.AvailableFreeSpace;
            var run = await runner.RunAsync("defrag.exe", $"{drive} /O", TimeSpan.FromMinutes(30), null, ct).ConfigureAwait(false);
            var a = OptimizeAssess.AssessDefrag(run);
            steps.Add(new OptimizeStep("Disk " + drive, "Windows storage optimiser (TRIM / defragment)", $"{freeBefore / 1073741824.0:0.0} GB free", $"{new DriveInfo(drive).AvailableFreeSpace / 1073741824.0:0.0} GB free",
                a.Summary, a.Verdict is RepairVerdict.Succeeded or RepairVerdict.SucceededWithWarnings));
        }
        if (steps.Count == 0) steps.Add(new OptimizeStep("Disks", "Windows storage optimiser", "-", "-", "No NTFS fixed drive was found.", false));
        return steps;
    }

    /// <summary>Restore point, junk cleanup of safe locations only, DNS cache refresh.</summary>
    public static async Task<IReadOnlyList<OptimizeStep>> OptimizeSystemAsync(CancellationToken ct)
    {
        var steps = new List<OptimizeStep>();
        string? rp = await Task.Run(() => RestorePoint.Create("NILCE Professional: before optimisation"), ct).ConfigureAwait(false);
        steps.Add(new OptimizeStep("System", "Create restore point", "-", rp is null ? "created" : "not created", rp is null ? "A restore point was created so you can roll back." : "Skipped: " + rp, rp is null));

        long freed = 0; int deleted = 0, skipped = 0;
        await Task.Run(() =>
        {
            foreach (var loc in CleanupLocations.All().Where(l => l.Risk == CleanupRisk.Safe))
            {
                var scan = CleanupEngine.Scan(loc, ct);
                if (scan.Items.Count == 0) continue;
                var o = CleanupEngine.Delete(scan, ct);
                freed += o.BytesFreed; deleted += o.Deleted; skipped += o.Skipped;
            }
        }, ct).ConfigureAwait(false);
        steps.Add(new OptimizeStep("System", "Remove junk files (safe locations only)", "-", $"{OptimizeAssess.Mb(freed)} freed",
            $"{deleted} files removed, {skipped} skipped because they were in use or protected. Documents and browser passwords/history are never touched.", true));

        var dns = await RepairRunner.RunAsync(RepairCatalog.Get("dns-flush"), new ProcessRunner(), null, ct).ConfigureAwait(false);
        steps.Add(new OptimizeStep("System", "Refresh DNS cache", "-", "-", dns.Assessment.Summary, dns.Assessment.Verdict is RepairVerdict.Succeeded or RepairVerdict.SucceededWithWarnings));
        return steps;
    }
}
