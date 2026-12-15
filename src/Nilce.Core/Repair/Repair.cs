using System.Text;

namespace Nilce.Core.Repair;

public enum RepairRisk { Low, Medium }
public enum RepairVerdict { Succeeded, SucceededWithWarnings, Failed, NotRun }

/// <summary>An allowlisted repair. Only operations defined here can run; nothing arbitrary is ever executed.</summary>
public sealed record RepairOperation(
    string Id,
    string Title,
    string Problem,
    string Solution,
    RepairRisk Risk,
    bool NeedsAdmin,
    string Duration,
    bool MayNeedRestart,
    string BackupNote,
    string FileName,
    string Arguments,
    Func<RepairRunResult, RepairAssessment> Assess,
    RepairOperation? Verification = null);

public sealed record RepairRunResult(int ExitCode, string Output, TimeSpan Duration, bool TimedOut, bool Cancelled);

public sealed record RepairAssessment(RepairVerdict Verdict, string Summary);

public sealed record RepairReport(RepairOperation Operation, RepairRunResult Run, RepairAssessment Assessment, RepairAssessment? Verification);

public interface IProcessRunner
{
    Task<RepairRunResult> RunAsync(string fileName, string arguments, TimeSpan timeout, IProgress<string>? output, CancellationToken ct);
}

/// <summary>Allowlist of repair operations and the logic that judges their real output. A launched process is never treated as success by itself.</summary>
public static class RepairCatalog
{
    public static string Normalize(string text) => text.Replace("\0", "").Replace("\r", "");

    public static RepairAssessment AssessSfc(RepairRunResult r)
    {
        if (r.Cancelled) return new(RepairVerdict.NotRun, "Cancelled before it finished.");
        if (r.TimedOut) return new(RepairVerdict.Failed, "System File Checker did not finish in time.");
        string t = Normalize(r.Output).ToLowerInvariant();
        if (t.Contains("did not find any integrity violations")) return new(RepairVerdict.Succeeded, "No integrity violations found. System files are intact.");
        if (t.Contains("found corrupt files and successfully repaired")) return new(RepairVerdict.Succeeded, "Corrupt system files were found and repaired. A restart is recommended.");
        if (t.Contains("found corrupt files but was unable to fix")) return new(RepairVerdict.Failed, "Corrupt files were found but could not be repaired. Run the DISM repair, then run this again.");
        if (t.Contains("could not perform the requested operation") || t.Contains("must be an administrator")) return new(RepairVerdict.Failed, "Windows refused the operation. Run NILCE as administrator.");
        if (t.Contains("there is a system repair pending")) return new(RepairVerdict.Failed, "A system repair is pending. Restart Windows, then try again.");
        return r.ExitCode == 0
            ? new(RepairVerdict.SucceededWithWarnings, "SFC finished but its result message was not recognised. Check the details below.")
            : new(RepairVerdict.Failed, $"SFC failed with exit code {r.ExitCode}.");
    }

    public static RepairAssessment AssessSfcVerify(RepairRunResult r)
    {
        string t = Normalize(r.Output).ToLowerInvariant();
        if (t.Contains("did not find any integrity violations")) return new(RepairVerdict.Succeeded, "Verified: no integrity violations remain.");
        if (t.Contains("found integrity violations")) return new(RepairVerdict.Failed, "Verification found integrity violations still present.");
        return new(RepairVerdict.SucceededWithWarnings, "Verification result was not recognised.");
    }

    public static RepairAssessment AssessDism(RepairRunResult r)
    {
        if (r.Cancelled) return new(RepairVerdict.NotRun, "Cancelled before it finished.");
        if (r.TimedOut) return new(RepairVerdict.Failed, "DISM did not finish in time.");
        string t = Normalize(r.Output).ToLowerInvariant();
        if (t.Contains("error: 740") || t.Contains("elevated permissions")) return new(RepairVerdict.Failed, "DISM needs administrator rights. Run NILCE as administrator.");
        if (r.ExitCode != 0) return new(RepairVerdict.Failed, $"DISM failed with exit code {r.ExitCode} (0x{r.ExitCode:X}).");
        if (t.Contains("no component store corruption detected")) return new(RepairVerdict.Succeeded, "No component store corruption detected.");
        if (t.Contains("the component store is repairable")) return new(RepairVerdict.SucceededWithWarnings, "The component store is damaged but repairable. Run the DISM repair.");
        if (t.Contains("the restore operation completed successfully")) return new(RepairVerdict.Succeeded, "DISM restored the component store successfully.");
        if (t.Contains("the operation completed successfully")) return new(RepairVerdict.Succeeded, "DISM completed successfully.");
        return new(RepairVerdict.SucceededWithWarnings, "DISM exited normally but its message was not recognised.");
    }

    public static RepairAssessment AssessSimple(RepairRunResult r) =>
        r.Cancelled ? new(RepairVerdict.NotRun, "Cancelled.")
        : r.TimedOut ? new(RepairVerdict.Failed, "Timed out.")
        : r.ExitCode == 0 ? new(RepairVerdict.Succeeded, "Completed with exit code 0.")
        : new(RepairVerdict.Failed, $"Failed with exit code {r.ExitCode}.");

    public static RepairAssessment AssessDnsFlush(RepairRunResult r)
    {
        if (r.Cancelled) return new(RepairVerdict.NotRun, "Cancelled.");
        string t = Normalize(r.Output).ToLowerInvariant();
        if (r.ExitCode == 0 && t.Contains("successfully flushed")) return new(RepairVerdict.Succeeded, "The DNS resolver cache was flushed.");
        if (t.Contains("could not flush")) return new(RepairVerdict.Failed, "Windows could not flush the cache. Run NILCE as administrator.");
        return r.ExitCode == 0 ? new(RepairVerdict.SucceededWithWarnings, "Command finished but the confirmation message was not seen.") : new(RepairVerdict.Failed, $"Failed with exit code {r.ExitCode}.");
    }

    public static RepairAssessment AssessChkdsk(RepairRunResult r)
    {
        string t = Normalize(r.Output).ToLowerInvariant();
        if (t.Contains("windows has scanned the file system and found no problems")) return new(RepairVerdict.Succeeded, "The file system was scanned online and no problems were found.");
        if (r.ExitCode == 0) return new(RepairVerdict.Succeeded, "Scan finished with exit code 0.");
        if (r.ExitCode == 1 || r.ExitCode == 2) return new(RepairVerdict.SucceededWithWarnings, "Problems were found or need a restart to fix.");
        return new(RepairVerdict.Failed, $"Disk scan failed with exit code {r.ExitCode}.");
    }

    private static readonly RepairOperation SfcVerify = new("sfc-verify", "Verify system files", "", "", RepairRisk.Low, true, "5-15 minutes", false, "None needed",
        "sfc.exe", "/verifyonly", AssessSfcVerify);

    public static IReadOnlyList<RepairOperation> All { get; } = new[]
    {
        new RepairOperation("sfc", "System File Checker (repair)", "Damaged or missing Windows system files can cause crashes and errors.",
            "Scans protected system files and replaces damaged ones from the local cache.", RepairRisk.Low, true, "5-20 minutes", true,
            "Windows keeps its own copy of replaced files; a restore point is recommended", "sfc.exe", "/scannow", AssessSfc, SfcVerify),
        new RepairOperation("dism-check", "DISM: check component store", "Checks whether the Windows component store is corrupted.",
            "Quick read-only check of the Windows image.", RepairRisk.Low, true, "1-2 minutes", false, "None needed (read-only)",
            "dism.exe", "/Online /Cleanup-Image /CheckHealth", AssessDism),
        new RepairOperation("dism-scan", "DISM: scan component store", "A deeper check for component store corruption.",
            "Full read-only scan of the Windows image.", RepairRisk.Low, true, "5-15 minutes", false, "None needed (read-only)",
            "dism.exe", "/Online /Cleanup-Image /ScanHealth", AssessDism),
        new RepairOperation("dism-restore", "DISM: repair component store", "Repairs the Windows component store so System File Checker can work.",
            "Downloads and replaces damaged components using Windows Update.", RepairRisk.Medium, true, "10-30 minutes (needs internet)", true,
            "Create a restore point first", "dism.exe", "/Online /Cleanup-Image /RestoreHealth", AssessDism),
        new RepairOperation("dns-flush", "Flush DNS cache", "Stale DNS records can make websites fail to load or load the wrong server.",
            "Clears the Windows DNS resolver cache. It is rebuilt automatically.", RepairRisk.Low, true, "A few seconds", false,
            "None needed", "ipconfig.exe", "/flushdns", AssessDnsFlush),
        new RepairOperation("winsock-reset", "Reset network stack (Winsock)", "Corrupted network settings can break all connections.",
            "Resets the Winsock catalog to its defaults. Your connection may drop and a restart is required.", RepairRisk.Medium, true, "A few seconds", true,
            "Create a restore point first; VPN and security software network components may need reinstalling", "netsh.exe", "winsock reset", AssessSimple),
        new RepairOperation("chkdsk-scan", "Check disk for file system errors (online scan)", "File system errors can cause crashes and data loss.",
            "Runs a read-only online scan of the system drive. It does not change anything.", RepairRisk.Low, true, "2-10 minutes", false,
            "None needed (read-only)", "chkdsk.exe", "%SystemDrive% /scan", AssessChkdsk),
    };

    public static RepairOperation Get(string id) => All.First(o => o.Id == id);
}

/// <summary>Runs an allowlisted operation and returns the evidence.</summary>
public static class RepairRunner
{
    public static async Task<RepairReport> RunAsync(RepairOperation op, IProcessRunner runner, IProgress<string>? output, CancellationToken ct)
    {
        var args = op.Arguments.Replace("%SystemDrive%", Environment.GetEnvironmentVariable("SystemDrive") ?? "C:");
        var run = await runner.RunAsync(op.FileName, args, TimeSpan.FromMinutes(60), output, ct).ConfigureAwait(false);
        var assessment = op.Assess(run);
        RepairAssessment? verification = null;
        if (op.Verification is { } v && assessment.Verdict is RepairVerdict.Succeeded or RepairVerdict.SucceededWithWarnings && !run.Cancelled)
        {
            var vrun = await runner.RunAsync(v.FileName, v.Arguments, TimeSpan.FromMinutes(60), output, ct).ConfigureAwait(false);
            verification = v.Assess(vrun);
        }
        return new RepairReport(op, run, assessment, verification);
    }
}
