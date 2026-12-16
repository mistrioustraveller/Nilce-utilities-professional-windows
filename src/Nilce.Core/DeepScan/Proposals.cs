using Nilce.Core.Scanning;

namespace Nilce.Core.DeepScan;

/// <summary>How a proposed fix is carried out. Everything except Manual maps to an allowlisted NILCE operation.</summary>
public enum FixKind { Repair, Cleanup, Optimize, Defender, Navigate, Manual, Quarantine, ResetProxy, CleanHosts }

/// <summary>A concrete repair proposal for one problem found by a scan.</summary>
public sealed record Proposal(
    string CheckId,
    string Problem,
    string Detail,
    Severity Severity,
    ScanCategory Category,
    string ProposedFix,
    FixKind Kind,
    string? ActionId,
    bool NeedsAdmin,
    string Risk);

public static class ProposalBuilder
{
    public static IReadOnlyList<Proposal> ForAll(IEnumerable<Finding> findings) =>
        findings.Where(f => f.Severity is Severity.Critical or Severity.AttentionRequired or Severity.OptimizationAvailable or Severity.Unknown)
                .Select(For)
                .OrderBy(p => Rank(p.Severity))
                .ToList();

    private static int Rank(Severity s) => s switch { Severity.Critical => 0, Severity.AttentionRequired => 1, Severity.OptimizationAvailable => 2, _ => 3 };

    public static Proposal For(Finding f)
    {
        Proposal P(string fix, FixKind kind, string? action, bool admin, string risk) =>
            new(f.CheckId, f.Title, f.Detail, f.Severity, f.Category, fix, kind, action, admin, risk);

        if (f.Severity == Severity.Unknown)
            return P("NILCE could not measure this. Run NILCE as administrator and scan again; if it stays unavailable, the reason shown is the real cause.",
                FixKind.Manual, null, false, "None");

        string id = f.CheckId;
        if (id.StartsWith("deep.malware")) return P("Run a full Microsoft Defender scan, then review and remove or quarantine what Defender reports in Windows Security.", FixKind.Defender, "defender:full", false, "Low: Defender decides what is malicious");
        if (id.StartsWith("deep.suspicious")) return P("Open Threat Check, scan each flagged program with Defender and remove only what Defender confirms or you do not recognise.", FixKind.Navigate, "nav:threat", false, "Low: nothing is deleted automatically");
        if (id.StartsWith("deep.sfc")) return P("Run System File Checker to repair damaged Windows files.", FixKind.Repair, "sfc", true, "Low");
        if (id.StartsWith("deep.dism")) return P("Repair the Windows component store with DISM, then run System File Checker.", FixKind.Repair, "dism-restore", true, "Medium: needs internet and a restore point is created first");
        if (id.StartsWith("deep.chkdsk")) return P("Run the disk file system check and review the result.", FixKind.Repair, "chkdsk-scan", true, "Low: read-only scan");
        if (id.StartsWith("deep.junk") || id == "storage.temp") return P("Clean temporary files, caches, crash dumps and update leftovers (your documents are never touched).", FixKind.Cleanup, "cleanup:safe", false, "Low");
        return id switch
        {
            "storage.space" => P("Free space: clean junk files first, then review large and duplicate files.", FixKind.Cleanup, "cleanup:safe", false, "Low"),
            "hardware.disk" => P("Back up your important files now. Then run the disk check; if Windows reports the drive as failing, replace it.", FixKind.Repair, "chkdsk-scan", true, "Low to run; a failing disk needs replacing"),
            "memory.pressure" => P("Release memory held by background programs, and review the largest memory users.", FixKind.Optimize, "opt:ram", false, "Low: programs keep running"),
            "memory.top" => P("Review the largest memory users in Process Manager.", FixKind.Navigate, "nav:processes", false, "None"),
            "performance.startup" => P("Disable startup programs you do not need (reversible).", FixKind.Navigate, "nav:startup", false, "Low: can be re-enabled"),
            "security.defender" => f.Title.Contains("date", StringComparison.OrdinalIgnoreCase) || f.Title.Contains("definition", StringComparison.OrdinalIgnoreCase)
                ? P("Update Microsoft Defender definitions now.", FixKind.Defender, "defender:update", false, "Low")
                : P("Open Windows Security and turn real-time protection back on, unless another antivirus is installed.", FixKind.Navigate, "nav:security", false, "None"),
            "security.firewall" => P("Open Windows Security and turn the firewall on for all networks.", FixKind.Navigate, "nav:security", false, "None"),
            "security.services" => P("Start the stopped security service from Windows Services, or restart the computer. If it keeps stopping, run the system file repair.", FixKind.Repair, "sfc", true, "Low"),
            "stability.events" or "stability.crashes" => P("Repair Windows system files, which is the most common cause of repeated crashes and errors.", FixKind.Repair, "sfc", true, "Low"),
            "os.restart" => P("Save your work and restart Windows to finish pending updates.", FixKind.Manual, null, false, "None"),
            "network.internet" => P("Flush the DNS cache; if the connection is still down, restart the router and open the Network screen for tests.", FixKind.Repair, "dns-flush", true, "Low"),
            "hardware.battery" => P("Battery wear is physical. Reduce heat, use the battery-saver power plan, and consider replacing the battery.", FixKind.Manual, null, false, "None"),
            _ => P(f.Recommendation ?? "Review the details of this finding.", FixKind.Manual, null, false, "None"),
        };
    }
}
