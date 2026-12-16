using Nilce.Core.Repair;

namespace Nilce.Core.Optimize;

/// <summary>One optimisation step with measured before and after values.</summary>
public sealed record OptimizeStep(string Area, string Action, string Before, string After, string Result, bool Succeeded, Func<string?>? Undo = null);

public static class OptimizeAssess
{
    /// <summary>Judges <c>defrag X: /O</c> (TRIM for SSDs, defragmentation for hard disks) from its real output.</summary>
    public static RepairAssessment AssessDefrag(RepairRunResult r)
    {
        string t = RepairCatalog.Normalize(r.Output);
        if (r.TimedOut) return new(RepairVerdict.Failed, "Disk optimisation timed out.");
        if (r.Cancelled) return new(RepairVerdict.NotRun, "Cancelled.");
        if (t.Contains("administrator", StringComparison.OrdinalIgnoreCase) && r.ExitCode != 0) return new(RepairVerdict.Failed, "Needs administrator rights.");
        if (r.ExitCode == 0 && (t.Contains("completed successfully", StringComparison.OrdinalIgnoreCase) || t.Contains("optimization", StringComparison.OrdinalIgnoreCase) || t.Contains("retrim", StringComparison.OrdinalIgnoreCase)))
            return new(RepairVerdict.Succeeded, "Windows reported the optimisation completed.");
        if (r.ExitCode == 0) return new(RepairVerdict.SucceededWithWarnings, "Windows finished without errors but gave no confirmation text.");
        return new(RepairVerdict.Failed, $"Windows reported an error (exit code {r.ExitCode}).");
    }

    public static string Mb(long bytes) => $"{bytes / 1048576.0:0} MB";
}
