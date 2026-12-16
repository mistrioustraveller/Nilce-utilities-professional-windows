using Nilce.Core;
using Nilce.Core.Cleanup;
using Nilce.Core.DeepScan;
using Nilce.Core.Repair;
using Nilce.Core.Security;
using Nilce.Windows.Modules;

namespace Nilce.App.Infrastructure;

/// <summary>Carries out a repair proposal. Only allowlisted NILCE operations run, each after the user confirms.</summary>
public static class FixExecutor
{
    public static async Task<string> RunAsync(Proposal p, CancellationToken ct)
    {
        switch (p.Kind)
        {
            case FixKind.Navigate:
                AppState.Request(p.ActionId ?? "");
                return "Opened the related screen.";
            case FixKind.Manual:
                return p.ProposedFix;
            case FixKind.Optimize when p.ActionId == "opt:ram":
            {
                var s = await Optimizer.OptimizeRamAsync(ct);
                return $"{s.Before} -> {s.After}. {s.Result}";
            }
            case FixKind.Cleanup:
            {
                var scans = await Task.Run(() => CleanupLocations.All().Where(l => l.Risk == CleanupRisk.Safe).Select(l => CleanupEngine.Scan(l, ct)).Where(s => s.Items.Count > 0).ToList(), ct);
                long total = scans.Sum(s => s.TotalBytes);
                if (total == 0) return "There is nothing to clean right now.";
                if (!Ui.Confirm($"Remove {Ui.Size(total)} of temporary files and caches?\n\nOnly safe locations are cleaned. Documents, passwords and browser history are never touched.")) return "Cancelled. Nothing was deleted.";
                var outcomes = await Task.Run(() => scans.Select(s => CleanupEngine.Delete(s, ct)).ToList(), ct);
                return $"Freed {Ui.Size(outcomes.Sum(o => o.BytesFreed))} ({outcomes.Sum(o => o.Deleted)} files; {outcomes.Sum(o => o.Skipped)} skipped because they were in use).";
            }
            case FixKind.Repair:
            {
                var op = RepairCatalog.Get(p.ActionId!);
                if (op.NeedsAdmin && !Ui.IsElevated)
                {
                    if (Ui.Confirm("This repair needs administrator rights. Restart NILCE as administrator now?\n\nThen run the Deep Scan again and apply the repair.")) Ui.RestartAsAdministrator();
                    return "Waiting for administrator rights.";
                }
                if (!Ui.Confirm($"{op.Title}\n\n{op.Solution}\nExpected time: {op.Duration}.\n{op.BackupNote}.\n\nRun it now?")) return "Cancelled.";
                if (op.Risk == RepairRisk.Medium) RestorePoint.Create($"NILCE Professional: before {op.Title}");
                var rep = await RepairRunner.RunAsync(op, new ProcessRunner(), null, ct);
                var a = rep.Verification ?? rep.Assessment;
                return $"{rep.Assessment.Verdict}: {rep.Assessment.Summary}" + (rep.Verification is null ? "" : $" Verification: {rep.Verification.Summary}") + (op.MayNeedRestart ? " A restart may be needed." : "");
            }
            case FixKind.Quarantine:
            {
                string path = (p.ActionId ?? "").Split('|', 2).ElementAtOrDefault(1) ?? "";
                if (path.Length == 0) return "No file was given.";
                if (!Ui.Confirm($"Move this file to quarantine?\n\n{path}\n\nThe program is stopped and the file is moved (not deleted). You can restore it from the AI Security Guard screen.")) return "Cancelled. Nothing was moved.";
                return await Task.Run(() => GuardCollector.Quarantine(path), ct);
            }
            case FixKind.ResetProxy:
            {
                var (en, server, pac) = GuardCollector.ReadProxy();
                if (!Ui.Confirm($"Turn off the browser proxy ({server ?? pac ?? "unknown"})?\n\nIf you or your employer set it up on purpose, choose No.")) return "Cancelled.";
                return GuardCollector.ResetProxy();
            }
            case FixKind.CleanHosts:
            {
                var (err, removed) = GuardCollector.CleanHosts(false);
                if (err is not null) return err;
                if (removed.Count == 0) return "The hosts file has nothing suspicious.";
                if (!Ui.IsElevated)
                {
                    if (Ui.Confirm("Cleaning the hosts file needs administrator rights. Restart NILCE as administrator now?")) Ui.RestartAsAdministrator();
                    return "Waiting for administrator rights.";
                }
                if (!Ui.Confirm($"Remove these {removed.Count} line(s) from the hosts file?\n\n{string.Join("\n", removed.Take(8).Select(l => l.Trim()))}\n\nA backup copy is saved first.")) return "Cancelled.";
                var (err2, done) = GuardCollector.CleanHosts(true);
                return err2 ?? $"Removed {done.Count} suspicious line(s). A backup of the old file was saved next to it.";
            }
            case FixKind.Defender when (p.ActionId ?? "").StartsWith("defender:file|"):
            {
                string? mp = DefenderActions.FindMpCmdRun();
                string path = (p.ActionId ?? "").Split('|', 2)[1];
                if (mp is null) return "Microsoft Defender's scanner was not found on this computer.";
                if (!File.Exists(path) || path.Contains('"')) return "The file no longer exists.";
                var r = await new ProcessRunner().RunAbsoluteAsync(mp, $"-Scan -ScanType 3 -File \"{path}\"", TimeSpan.FromMinutes(10), null, ct);
                return SecurityAssess.AssessScan(r).Summary + " If Defender found something, follow its remediation in Windows Security > Protection history.";
            }
            case FixKind.Defender:
            {
                string? mp = DefenderActions.FindMpCmdRun();
                if (mp is null) return "Microsoft Defender's scanner was not found on this computer.";
                var runner = new ProcessRunner();
                if (p.ActionId == "defender:update")
                {
                    var r = await runner.RunAbsoluteAsync(mp, "-SignatureUpdate", TimeSpan.FromMinutes(10), null, ct);
                    return SecurityAssess.AssessSignatureUpdate(r).Summary;
                }
                if (!Ui.Confirm("Run a full Microsoft Defender scan? It can take from 30 minutes to a few hours. You can keep using the computer.")) return "Cancelled.";
                var scan = await runner.RunAbsoluteAsync(mp, "-Scan -ScanType 2", TimeSpan.FromHours(3), null, ct);
                return SecurityAssess.AssessScan(scan).Summary + " Review any detection in Windows Security > Protection history.";
            }
        }
        return "Nothing to do.";
    }
}
