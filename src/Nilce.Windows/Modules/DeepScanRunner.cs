using System.Runtime.Versioning;
using Nilce.Core;
using Nilce.Core.DeepScan;
using Nilce.Core.Repair;
using Nilce.Core.Scanning;
using Nilce.Core.Security;
using Nilce.Windows.Checks;

namespace Nilce.Windows.Modules;

public sealed record DeepScanOptions(bool IncludeLongChecks = true, bool IncludeDefenderScan = true);

/// <summary>
/// One-click deep scan: the quick checks plus disk, system files, component store, junk, suspicious programs and a Microsoft Defender scan.
/// Every step reports what it really measured; a step that cannot run is listed as not run, never invented.
/// </summary>
[SupportedOSPlatform("windows")]
public static class DeepScanRunner
{
    private sealed class Check(string id, string name, ScanCategory cat, Func<CancellationToken, Task<IReadOnlyList<Finding>>> run) : IScanCheck
    {
        public string Id => id; public string DisplayName => name; public ScanCategory Category => cat;
        public Task<IReadOnlyList<Finding>> RunAsync(CancellationToken ct) => run(ct);
    }

    private static Task<IReadOnlyList<Finding>> One(Finding f) => Task.FromResult<IReadOnlyList<Finding>>(new[] { f });

    private static Finding FromRepair(string id, ScanCategory cat, string title, RepairReport rep, string okTitle, string badTitle)
    {
        var a = rep.Verification ?? rep.Assessment;
        string detail = a.Summary;
        return a.Verdict switch
        {
            RepairVerdict.Succeeded => new Finding(id, cat, Severity.Healthy, okTitle, detail),
            RepairVerdict.SucceededWithWarnings => new Finding(id, cat, Severity.AttentionRequired, badTitle, detail),
            RepairVerdict.Failed => new Finding(id, cat, Severity.AttentionRequired, badTitle, detail),
            _ => new Finding(id, cat, Severity.Unknown, title, detail),
        };
    }

    public static IReadOnlyList<IScanCheck> BuildChecks(ISystemProbe probe, DeepScanOptions opt, List<string> notRun)
    {
        var runner = new ProcessRunner();
        bool admin = ProcessRunner.IsElevated();
        var checks = new List<IScanCheck>(WindowsChecks.QuickScan(probe));

        void AdminRepair(string checkId, string name, ScanCategory cat, string opId, string okTitle, string badTitle, string failId)
        {
            checks.Add(new Check(checkId, name, cat, async ct =>
            {
                if (!admin) { notRun.Add($"{name}: needs administrator rights"); return await One(new Finding(checkId, cat, Severity.Unknown, name, "Needs administrator rights. Use \"Restart as administrator\" and run the Deep Scan again.")); }
                var rep = await RepairRunner.RunAsync(RepairCatalog.Get(opId), runner, null, ct).ConfigureAwait(false);
                var f = FromRepair(checkId, cat, name, rep, okTitle, badTitle);
                return await One(f.Severity == Severity.AttentionRequired ? f with { CheckId = failId } : f);
            }));
        }

        AdminRepair("deep.dism.check", "Checking the Windows component store (DISM)", ScanCategory.OperatingSystem, "dism-check", "Windows component store is healthy", "Windows component store has a problem", "deep.dism.check");
        if (opt.IncludeLongChecks)
        {
            AdminRepair("deep.chkdsk", "Scanning the disk file system (chkdsk, read-only)", ScanCategory.Storage, "chkdsk-scan", "Disk file system has no errors", "Disk file system reported a problem", "deep.chkdsk");
            checks.Add(new Check("deep.sfc", "Verifying Windows system files (SFC, read-only)", ScanCategory.OperatingSystem, async ct =>
            {
                if (!admin) { notRun.Add("System file verification: needs administrator rights"); return await One(new Finding("deep.sfc", ScanCategory.OperatingSystem, Severity.Unknown, "System file verification", "Needs administrator rights.")); }
                var sfcVerify = RepairCatalog.Get("sfc").Verification!;
                var run = await runner.RunAsync(sfcVerify.FileName, sfcVerify.Arguments, TimeSpan.FromMinutes(30), null, ct).ConfigureAwait(false);
                var a = sfcVerify.Assess(run);
                return await One(a.Verdict == RepairVerdict.Succeeded ? new Finding("deep.sfc", ScanCategory.OperatingSystem, Severity.Healthy, "Windows system files are intact", a.Summary)
                    : a.Verdict == RepairVerdict.NotRun ? new Finding("deep.sfc", ScanCategory.OperatingSystem, Severity.Unknown, "System file verification", a.Summary)
                    : new Finding("deep.sfc", ScanCategory.OperatingSystem, Severity.AttentionRequired, "Windows system files have problems", a.Summary));
            }));
        }
        else notRun.Add("Long checks skipped by option: disk file-system scan (chkdsk) and system file verification (SFC)");

        checks.Add(new Check("deep.junk", "Measuring junk files", ScanCategory.Storage, ct => Task.Run<IReadOnlyList<Finding>>(() =>
        {
            long total = 0;
            foreach (var loc in CleanupLocations.All().Where(l => l.Risk == Nilce.Core.Cleanup.CleanupRisk.Safe))
                total += Nilce.Core.Cleanup.CleanupEngine.Scan(loc, ct).TotalBytes;
            return new[] { total > 500L * 1048576
                ? new Finding("deep.junk", ScanCategory.Storage, Severity.OptimizationAvailable, $"{total / 1048576.0:0} MB of junk files", "Temporary files, caches and update leftovers that are safe to remove.")
                : new Finding("deep.junk", ScanCategory.Storage, Severity.Healthy, "Little junk on this computer", $"{total / 1048576.0:0} MB of removable temporary files.") };
        }, ct)));

        checks.Add(new Check("deep.suspicious", "Inspecting running and startup programs", ScanCategory.Security, ct => Task.Run<IReadOnlyList<Finding>>(() =>
        {
            var items = SignatureVerifier.RunningPrograms().Concat(SignatureVerifier.StartupPrograms()).ToList();
            var results = items.Select(ThreatHeuristics.Analyze).ToList();
            var flagged = results.Where(r => r.Level >= SuspicionLevel.Medium).OrderByDescending(r => r.Score).ToList();
            if (flagged.Count == 0) return new[] { new Finding("deep.suspicious", ScanCategory.Security, Severity.Healthy, "No suspicious programs flagged", $"{items.Count} programs inspected for signature, location and name tricks (a heuristic, not an antivirus).") };
            string list = string.Join("; ", flagged.Take(5).Select(r => $"{r.Item.Name} ({string.Join(" ", r.Reasons.Take(2))})"));
            return new[] { new Finding("deep.suspicious", ScanCategory.Security, Severity.AttentionRequired, $"{flagged.Count} program(s) look suspicious", list + ". This is a warning sign, not proof; Defender gives the verdict.") };
        }, ct)));

        checks.Add(new Check("deep.malware.history", "Reading Microsoft Defender threat history", ScanCategory.Security, ct => Task.Run<IReadOnlyList<Finding>>(() =>
        {
            var hist = DefenderActions.ThreatHistory();
            var active = hist.Where(h => h.Active).ToList();
            if (active.Count > 0) return new[] { new Finding("deep.malware.history", ScanCategory.Security, Severity.Critical, $"Defender reports {active.Count} active threat(s)", string.Join("; ", active.Take(5).Select(a => a.Name))) };
            return new[] { new Finding("deep.malware.history", ScanCategory.Security, Severity.Healthy, "No active threats in Defender history", $"{hist.Count} past detection(s) recorded.") };
        }, ct)));

        if (opt.IncludeDefenderScan)
        {
            checks.Add(new Check("deep.malware", "Scanning for malware with Microsoft Defender", ScanCategory.Security, async ct =>
            {
                string? mp = DefenderActions.FindMpCmdRun();
                if (mp is null) { notRun.Add("Malware scan: Microsoft Defender's scanner was not found"); return await One(new Finding("deep.malware", ScanCategory.Security, Severity.Unknown, "Malware scan", "Microsoft Defender's scanner was not found on this computer.")); }
                var run = await runner.RunAbsoluteAsync(mp, "-Scan -ScanType 1", TimeSpan.FromMinutes(30), null, ct).ConfigureAwait(false);
                var a = SecurityAssess.AssessScan(run);
                return await One(a.Verdict switch
                {
                    RepairVerdict.Succeeded => new Finding("deep.malware", ScanCategory.Security, Severity.Healthy, "Defender quick scan found no threats", a.Summary),
                    RepairVerdict.SucceededWithWarnings when SecurityAssess.FoundThreats(a) => new Finding("deep.malware", ScanCategory.Security, Severity.Critical, "Defender reported a threat", a.Summary),
                    RepairVerdict.SucceededWithWarnings => new Finding("deep.malware", ScanCategory.Security, Severity.Unknown, "Malware scan result not recognised", a.Summary + " NILCE does not treat this as a threat."),
                    RepairVerdict.NotRun => new Finding("deep.malware", ScanCategory.Security, Severity.Unknown, "Malware scan", a.Summary),
                    _ => new Finding("deep.malware", ScanCategory.Security, Severity.Unknown, "Malware scan could not complete", a.Summary),
                });
            }));
        }
        else notRun.Add("Microsoft Defender scan skipped by option");
        return checks;
    }

    public static async Task<DeepScanResult> RunAsync(ISystemProbe probe, DeepScanOptions opt, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        var notRun = new List<string>();
        var checks = BuildChecks(probe, opt, notRun);
        var started = DateTime.Now;
        var scan = await new ScanEngine().RunAsync(ScanMode.Complete, checks, progress, ct).ConfigureAwait(false);
        var proposals = ProposalBuilder.ForAll(scan.Findings);
        return new DeepScanResult(typeof(DeepScanRunner).Assembly.GetName().Version?.ToString(3) ?? "0.1.0", started, probe.GetMachineInfo(), scan, proposals, notRun.Distinct().ToList());
    }
}
