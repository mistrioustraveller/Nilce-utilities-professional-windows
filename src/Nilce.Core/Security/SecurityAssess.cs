using Nilce.Core.Repair;

namespace Nilce.Core.Security;

/// <summary>Interprets the output of Microsoft Defender's command-line tool (MpCmdRun.exe), which NILCE runs silently.</summary>
public static class SecurityAssess
{
    public static RepairAssessment AssessScan(RepairRunResult r)
    {
        if (r.Cancelled) return new(RepairVerdict.NotRun, "Scan cancelled.");
        if (r.TimedOut) return new(RepairVerdict.Failed, "The scan did not finish in time.");
        string t = RepairCatalog.Normalize(r.Output).ToLowerInvariant();
        if (t.Contains("found no threats")) return new(RepairVerdict.Succeeded, "Microsoft Defender finished the scan and found no threats.");
        var m = System.Text.RegularExpressions.Regex.Match(t, @"found (\d+) threats?");
        if (m.Success) return new(RepairVerdict.SucceededWithWarnings, $"Microsoft Defender found {m.Groups[1].Value} threat(s). Open Windows Security to review and remove them.");
        if (r.ExitCode == 0) return new(RepairVerdict.SucceededWithWarnings, "The scan finished but Defender's result message was not recognised. Check Windows Security.");
        return new(RepairVerdict.Failed, $"The scan failed (exit code {r.ExitCode}). Microsoft Defender may be turned off or managed by another antivirus.");
    }

    /// <summary>True only when Defender itself reported threats; an unrecognised result message is not a threat.</summary>
    public static bool FoundThreats(RepairAssessment a) => a.Verdict == RepairVerdict.SucceededWithWarnings && a.Summary.Contains("threat(s)");

    public static RepairAssessment AssessSignatureUpdate(RepairRunResult r)
    {
        if (r.Cancelled) return new(RepairVerdict.NotRun, "Update cancelled.");
        string t = RepairCatalog.Normalize(r.Output).ToLowerInvariant();
        if (r.ExitCode == 0 && (t.Contains("signature update finished") || t.Contains("update completed"))) return new(RepairVerdict.Succeeded, "Malware definitions are up to date.");
        if (r.ExitCode == 0) return new(RepairVerdict.SucceededWithWarnings, "The update command finished but did not confirm. Check the definition age on the dashboard.");
        return new(RepairVerdict.Failed, $"Definition update failed (exit code {r.ExitCode}). Check your internet connection.");
    }
}
