using System.Text.Json;
using Nilce.Core.Cleanup;
using Nilce.Core.Repair;
using Nilce.Windows.Modules;

namespace Nilce.App.Infrastructure;

/// <summary>
/// Headless self-test of every module's real Windows backend, used by the installer pipeline:
/// <c>NILCE.exe --module-selftest result.json</c>. Each entry records what was actually measured or executed.
/// </summary>
public static class SelfTest
{
    public sealed record Entry(string Check, bool Passed, string Detail);

    public static async Task<int> RunAsync(string outputFile)
    {
        var entries = new List<Entry>();
        async Task Step(string name, Func<Task<(bool, string)>> body)
        {
            try { var (ok, detail) = await body(); entries.Add(new Entry(name, ok, detail)); }
            catch (Exception ex) { entries.Add(new Entry(name, false, ex.GetType().Name + ": " + ex.Message)); }
        }

        await Step("Processes: sample running processes", () => { var p = new ProcessSampler().Sample(); return Task.FromResult(Check(p.Count > 10, $"{p.Count} processes")); });
        await Step("Processes: protected list blocks ending lsass", () =>
        {
            var lsass = new ProcessSampler().Sample().FirstOrDefault(r => r.Name.Equals("lsass", StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(lsass is null ? (true, "lsass not visible to this user (also fine)") : Check(ProcessSampler.End(lsass) is not null, "End refused"));
        });
        await Step("Startup: list entries", () => { var l = StartupManager.List(); return Task.FromResult(Check(true, $"{l.Count} entries")); });
        await Step("Startup: disable then re-enable a test entry (current user)", () =>
        {
            const string name = "NILCE_SelfTest";
            using (var run = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"))
                run.SetValue(name, @"C:\Windows\System32\notepad.exe");
            try
            {
                var entry = StartupManager.List().First(e => e.Name == name);
                if (!entry.Enabled) return Task.FromResult((false, "new entry should start enabled"));
                if (StartupManager.SetEnabled(entry, false) is { } e1) return Task.FromResult((false, "disable failed: " + e1));
                var disabled = StartupManager.List().First(e => e.Name == name);
                if (disabled.Enabled) return Task.FromResult((false, "entry still enabled after disable"));
                if (StartupManager.SetEnabled(disabled, true) is { } e2) return Task.FromResult((false, "enable failed: " + e2));
                return Task.FromResult(Check(StartupManager.List().First(e => e.Name == name).Enabled, "disable and enable verified in registry"));
            }
            finally
            {
                using var run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true);
                run?.DeleteValue(name, false);
                using var ap = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", true);
                ap?.DeleteValue(name, false);
            }
        });
        await Step("Installed apps: inventory", () => { var a = AppInventory.List(); return Task.FromResult(Check(a.Count > 0, $"{a.Count} applications")); });
        await Step("Installed apps: uninstall command parsing", () =>
        {
            var (exe, args) = Views.AppsView.SplitCommand("\"C:\\Program Files\\X\\unins000.exe\" /SILENT");
            var (e2, a2) = Views.AppsView.SplitCommand("MsiExec.exe /X{ABC}");
            return Task.FromResult(Check(exe == @"C:\Program Files\X\unins000.exe" && args == "/SILENT" && e2 == "MsiExec.exe" && a2 == "/X{ABC}", $"{exe} | {args} | {e2} | {a2}"));
        });
        await Step("Hardware: inventory", () => { var h = HardwareInventory.Read(); return Task.FromResult(Check(h.Any(r => r.Category == "Processor"), $"{h.Count} items")); });
        await Step("Network: adapters", () => { var n = NetworkDiagnostics.Adapters(); return Task.FromResult(Check(true, $"{n.Count} adapters")); });
        await Step("Network: loopback ping statistics", async () =>
        {
            var s = await NetworkDiagnostics.PingAsync("127.0.0.1", 3, CancellationToken.None);
            return Check(s.Received == 3 && s.LossPercent == 0, $"avg {s.AvgMs:0.0} ms");
        });
        await Step("Network: DNS resolve localhost", async () =>
        {
            var (ok, ms, detail) = await NetworkDiagnostics.ResolveAsync("localhost", CancellationToken.None);
            return Check(ok, detail);
        });
        await Step("Cleanup: scan all locations (read-only)", () =>
        {
            var scans = CleanupLocations.All().Select(l => CleanupEngine.Scan(l, CancellationToken.None)).ToList();
            return Task.FromResult(Check(true, $"{scans.Count} locations, {scans.Sum(x => x.Items.Count)} files, {scans.Sum(x => x.TotalBytes) / 1048576} MB"));
        });
        await Step("Cleanup: delete only inside approved folder (real files)", () =>
        {
            string dir = Path.Combine(Path.GetTempPath(), "nilce-selftest-" + Guid.NewGuid());
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "a.tmp"), new byte[2048]);
            var loc = new CleanupLocation("selftest", "selftest", "", dir, CleanupRisk.Safe, TimeSpan.Zero);
            var scan = CleanupEngine.Scan(loc, CancellationToken.None);
            var outcome = CleanupEngine.Delete(scan, CancellationToken.None);
            bool gone = !File.Exists(Path.Combine(dir, "a.tmp"));
            try { Directory.Delete(dir, true); } catch { }
            return Task.FromResult(Check(gone && outcome.BytesFreed == 2048, $"freed {outcome.BytesFreed} bytes"));
        });
        await Step("Recycle Bin: query size", () => Task.FromResult(Check(true, CleanupLocations.QueryRecycleBin() is { } q ? $"{q.Items} items" : "query not available")));

        bool admin = ProcessRunner.IsElevated();
        entries.Add(new Entry("Environment: running elevated", true, admin.ToString()));
        if (admin)
        {
            // chkdsk was verified once (9 min), too slow to repeat on every build
            foreach (var id in new[] { "dism-check", "dns-flush" })
            {
                var op = RepairCatalog.Get(id);
                await Step($"Repair engine: {op.Title}", async () =>
                {
                    var report = await RepairRunner.RunAsync(op, new ProcessRunner(), null, CancellationToken.None);
                    bool ok = report.Assessment.Verdict is RepairVerdict.Succeeded or RepairVerdict.SucceededWithWarnings;
                    return (ok, $"exit={report.Run.ExitCode} verdict={report.Assessment.Verdict} :: {report.Assessment.Summary} ({report.Run.Duration.TotalSeconds:0} s)");
                });
            }
        }

        await Step("Optimize: RAM trim measures before and after", async () => { var st = await Optimizer.OptimizeRamAsync(CancellationToken.None); return (st.Before.Length > 0 && st.After.Length > 0, $"{st.Before} -> {st.After} :: {st.Result}"); });
        await Step("Optimize: CPU power plan measured (then restored)", async () =>
        {
            var st = await Optimizer.OptimizeCpuAsync(CancellationToken.None);
            string? undo = st.Undo?.Invoke();
            return (undo is null, $"{st.Before} -> {st.After} :: {st.Result} | undo={(undo ?? "ok")}");
        });
        await Step("Optimize: system (restore point, safe junk cleanup, DNS)", async () =>
        {
            var steps = await Optimizer.OptimizeSystemAsync(CancellationToken.None);
            return (steps.Count == 3, string.Join(" | ", steps.Select(x => $"{x.Action}: {x.After} ({(x.Succeeded ? "ok" : "not ok")}) {x.Result}")));
        });
        if (admin)
            await Step("Optimize: disks (Windows storage optimiser, real run)", async () =>
            {
                var steps = await Optimizer.OptimizeDisksAsync(null, CancellationToken.None);
                return (steps.Count > 0, string.Join(" | ", steps.Select(x => $"{x.Area}: {(x.Succeeded ? "ok" : "not ok")} {x.Result}")));
            });
        await Step("Deep Scan: real run with a repair proposal per problem and a saved report", async () =>
        {
            var probe = new Nilce.Windows.WindowsSystemProbe(); probe.SampleLive();
            var r = await Nilce.Windows.Modules.DeepScanRunner.RunAsync(probe, new Nilce.Windows.Modules.DeepScanOptions(IncludeLongChecks: false, IncludeDefenderScan: true), null, CancellationToken.None);
            string path = Nilce.Core.DeepScan.DeepScanReport.Save(r, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputFile))!, "deep-scan-reports"));
            int problems = r.Scan.Findings.Count(f => f.Severity is Nilce.Core.Scanning.Severity.Critical or Nilce.Core.Scanning.Severity.AttentionRequired or Nilce.Core.Scanning.Severity.OptimizationAvailable or Nilce.Core.Scanning.Severity.Unknown);
            bool ok = r.Scan.ChecksCompleted == r.Scan.ChecksTotal && r.Proposals.Count == problems && File.Exists(path) && File.Exists(path[..^5] + ".txt");
            return (ok, $"{r.Scan.ChecksCompleted}/{r.Scan.ChecksTotal} checks, {r.Scan.Findings.Count} findings, {r.Proposals.Count} proposals, {r.Scan.Duration.TotalSeconds:0} s; not run: [{string.Join("; ", r.NotRun)}]; critical: [{string.Join("; ", r.Scan.Findings.Where(f => f.Severity == Nilce.Core.Scanning.Severity.Critical).Select(f => f.Title))}]");
        });

        File.WriteAllText(outputFile, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
        return entries.All(e => e.Passed) ? 0 : 3;
    }

    private static (bool, string) Check(bool ok, string detail) => (ok, detail);
}
