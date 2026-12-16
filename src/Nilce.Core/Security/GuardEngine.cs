using Nilce.Core.DeepScan;
using Nilce.Core.Scanning;

namespace Nilce.Core.Security;

public sealed record TaskEntry(string Name, string Command);
public sealed record ServiceEntry(string Name, string ImagePath);

public sealed record GuardInput(
    IReadOnlyList<SuspicionResult> Programs,
    IReadOnlyList<string> HostsLines,
    bool ProxyEnabled, string? ProxyServer, string? AutoConfigUrl,
    IReadOnlyList<TaskEntry> Tasks,
    IReadOnlyList<ServiceEntry> Services,
    bool? DefenderRealTime, int ActiveThreats);

public sealed record GuardReport(int? Score, IReadOnlyList<Proposal> Proposals, string Summary);

/// <summary>
/// The AI malware and spyware guard. It scores real evidence from this computer (unsigned programs in odd places, a tampered hosts file,
/// a hijacked proxy, scheduled tasks and services launched from user folders, known stalkerware names, Defender state) with transparent rules
/// and proposes a repair for each finding. It is NOT an antivirus: it cannot recognise malware by its code. Final verdicts on files
/// come from Microsoft Defender, and every repair is reversible and needs the user's confirmation.
/// </summary>
public static class GuardEngine
{
    private static readonly string[] Stalkerware = { "mspy", "flexispy", "spyera", "cocospy", "hoverwatch", "ikeymonitor", "spyrix", "refog", "kidlogger", "actualkeylogger", "revealer keylogger", "realtime-spy", "webwatcher", "spytech", "ardamax", "perfect keylogger" };
    private static readonly string[] SecurityVendors = { "microsoft.com", "windowsupdate", "defender", "kaspersky", "malwarebytes", "avast", "avg.com", "norton", "symantec", "mcafee", "bitdefender", "eset", "sophos", "virustotal", "trendmicro", "f-secure" };
    // ProgramData is deliberately not listed: Microsoft Defender, Chocolatey and many installers legitimately keep programs there.
    private static readonly string[] UserWritable = { @"\appdata\", @"\temp\", @"\users\public\", @"\downloads\", @"\$recycle.bin\" };
    private static readonly string[] KnownGoodTaskNames = { "googleupdate", "microsoftedgeupdate", "onedrive", "adobe", "zoom", "dropbox", "teams", "nvidia", "mozilla", "brave", "opera", "discord", "slack", "steam", "spotify" };

    public static bool IsUserWritablePath(string? p)
    {
        if (string.IsNullOrWhiteSpace(p)) return false;
        string l = p.Replace('/', '\\').ToLowerInvariant();
        return UserWritable.Any(l.Contains);
    }

    /// <summary>Hosts lines that redirect security sites, or send a normal website to a non-local address.</summary>
    public static bool IsSuspiciousHostsLine(string line)
    {
        string t = line.Split('#')[0].Trim();
        if (t.Length == 0) return false;
        var parts = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        string ip = parts[0];
        bool local = ip is "127.0.0.1" or "0.0.0.0" or "::1" or "::";
        foreach (var host in parts.Skip(1))
        {
            string h = host.ToLowerInvariant();
            if (SecurityVendors.Any(h.Contains)) return true; // blocking or redirecting security sites, even to loopback
            if (!local && !h.EndsWith(".local") && h != "localhost") return true;
        }
        return false;
    }

    public static IReadOnlyList<string> CleanHosts(IEnumerable<string> lines, out IReadOnlyList<string> removed)
    {
        var kept = new List<string>(); var gone = new List<string>();
        foreach (var l in lines) (IsSuspiciousHostsLine(l) ? gone : kept).Add(l);
        removed = gone;
        return kept;
    }

    public static GuardReport Analyze(GuardInput g)
    {
        var list = new List<Proposal>();
        Proposal P(string id, string title, string detail, Severity sev, string fix, FixKind kind, string? action, bool admin, string risk) =>
            new(id, title, detail, sev, ScanCategory.Security, fix, kind, action, admin, risk);

        list.AddRange(ProgramProposals(g.Programs));

        var bad = g.HostsLines.Where(IsSuspiciousHostsLine).ToList();
        if (bad.Count > 0)
        {
            bool sec = bad.Any(l => SecurityVendors.Any(v => l.ToLowerInvariant().Contains(v)));
            list.Add(P("guard.hosts", sec ? "The hosts file blocks security or update sites" : "The hosts file redirects websites", $"{bad.Count} suspicious line(s), for example: {bad[0].Trim()}. Malware edits this file to block antivirus updates or send you to fake sites.",
                sec ? Severity.Critical : Severity.AttentionRequired, "Remove the suspicious lines. NILCE saves a backup copy of the file first.", FixKind.CleanHosts, "hosts:clean", true, "Low: a backup is saved next to the file"));
        }

        if (g.ProxyEnabled || !string.IsNullOrWhiteSpace(g.AutoConfigUrl))
        {
            string srv = g.ProxyServer ?? g.AutoConfigUrl ?? "";
            bool local = srv.Contains("127.0.0.1") || srv.Contains("localhost");
            list.Add(P("guard.proxy", "A browser proxy is configured", $"Windows sends web traffic through: {srv}. Spyware uses a proxy to watch what you browse{(local ? " (this one points at this same computer, which is a classic sign)" : "; offices and VPNs also use one legitimately")}.",
                local ? Severity.AttentionRequired : Severity.OptimizationAvailable, "Turn the proxy off. If you or your employer set it on purpose, skip this.", FixKind.ResetProxy, "proxy:reset", false, "Low: only the proxy switch changes"));
        }

        foreach (var t in g.Tasks)
        {
            string cmd = t.Command ?? "";
            string l = cmd.ToLowerInvariant();
            bool hiddenScript = (l.Contains("powershell") && (l.Contains("-enc") || l.Contains("-w hidden") || l.Contains("-windowstyle hidden"))) || l.Contains("mshta") || (l.Contains("wscript") && l.Contains("http")) || l.Contains("frombase64string");
            bool known = KnownGoodTaskNames.Any(k => t.Name.ToLowerInvariant().Contains(k));
            if (hiddenScript)
                list.Add(P("guard.task", $"Scheduled task runs a hidden script: {t.Name.TrimStart('\\')}", $"Command: {Trim(cmd)}. Hidden or encoded scripts are a common way malware keeps itself running.", Severity.Critical,
                    "Run a full Microsoft Defender scan, then review the task in Task Scheduler.", FixKind.Defender, "defender:full", false, "Low: Defender decides"));
            else if (IsUserWritablePath(cmd) && !known)
                list.Add(P("guard.task", $"Scheduled task starts a program from a user folder: {t.Name.TrimStart('\\')}", $"Command: {Trim(cmd)}.", Severity.AttentionRequired,
                    "Scan the program with Microsoft Defender; remove the task only if you do not recognise it.", FixKind.Defender, "defender:file|" + FirstPath(cmd), false, "Low: a scan changes nothing"));
        }

        foreach (var s in g.Services.Where(s => IsUserWritablePath(s.ImagePath)))
            list.Add(P("guard.service", $"A Windows service runs from a user folder: {s.Name}", $"Image: {Trim(s.ImagePath)}. Legitimate services live in Program Files or Windows.", Severity.Critical,
                "Run a full Microsoft Defender scan and quarantine the program file.", FixKind.Quarantine, "quarantine|" + FirstPath(s.ImagePath), true, "Medium: stopping a service can affect the program that owns it"));

        if (g.DefenderRealTime == false)
            list.Add(P("guard.defender", "Real-time protection is off", "Nothing is watching files as they run, which is how infections spread.", Severity.Critical,
                "Open Windows Security and turn real-time protection on.", FixKind.Navigate, "nav:security", false, "None"));
        if (g.ActiveThreats > 0)
            list.Add(P("guard.threats", $"Defender reports {g.ActiveThreats} active threat(s)", "Defender has detected something that is still present.", Severity.Critical,
                "Run a full Microsoft Defender scan and follow its remediation in Windows Security.", FixKind.Defender, "defender:full", false, "Low: Defender decides"));

        var ordered = list.OrderByDescending(p => p.Severity).ToList();
        int crit = ordered.Count(p => p.Severity == Severity.Critical), att = ordered.Count(p => p.Severity == Severity.AttentionRequired), rest = ordered.Count - crit - att;
        int score = Math.Max(0, 100 - 30 * crit - 15 * att - 5 * rest);
        string summary = ordered.Count == 0 ? "No signs of malware or spyware were found in the places NILCE checks. This is not a guarantee: run a Defender scan for a file-level verdict."
            : $"{crit} critical, {att} need attention, {rest} to review. Each one has a proposed repair; nothing changes without your confirmation.";
        return new GuardReport(score, ordered, summary);
    }


    /// <summary>Turns suspicious programs (from the running-program check or the file scan) into repair proposals.</summary>
    public static IReadOnlyList<Proposal> ProgramProposals(IEnumerable<SuspicionResult> programs)
    {
        var list = new List<Proposal>();
        Proposal P(string id, string title, string detail, Severity sev, string fix, FixKind kind, string? action, bool admin, string risk) =>
            new(id, title, detail, sev, ScanCategory.Security, fix, kind, action, admin, risk);
        foreach (var r in programs.Where(x => x.Level >= SuspicionLevel.Medium && !string.IsNullOrEmpty(x.Item.Path)))
        {
            string name = r.Item.Name, why = string.Join(" ", r.Reasons);
            bool stalker = Stalkerware.Any(s => name.Replace(" ", "").Replace("-", "").ToLowerInvariant().Contains(s.Replace(" ", "")));
            if (stalker)
                list.Add(P("guard.stalkerware", $"Known spyware name: {name}", $"{name} matches a known spyware or keylogger product. {why}", Severity.Critical,
                    "Move it to quarantine (restorable) and run a Defender scan of the folder. If someone else may have installed it, change your passwords from another device.", FixKind.Quarantine, "quarantine|" + r.Item.Path, false, "Low: the file is moved, not deleted, and can be restored"));
            else if (r.Level == SuspicionLevel.High)
                list.Add(P("guard.program", $"Very suspicious program: {name}", $"{why} (score {r.Score}/100). Path: {r.Item.Path}", Severity.Critical,
                    "Move it to quarantine (restorable). Then scan it with Microsoft Defender for a verdict.", FixKind.Quarantine, "quarantine|" + r.Item.Path, false, "Low: the file is moved, not deleted, and can be restored"));
            else
                list.Add(P("guard.program", $"Program worth checking: {name}", $"{why} (score {r.Score}/100). Path: {r.Item.Path}", Severity.AttentionRequired,
                    "Scan this file with Microsoft Defender. Only quarantine it if Defender flags it or you do not recognise it.", FixKind.Defender, "defender:file|" + r.Item.Path, false, "Low: a scan changes nothing"));
        }

        return list;
    }

    private static string Trim(string s) => s.Length > 140 ? s[..140] + "..." : s;

    public static string FirstPath(string command)
    {
        string c = Environment.ExpandEnvironmentVariables(command.Trim());
        if (c.StartsWith('"') && c.IndexOf('"', 1) is int e && e > 0) return c[1..e];
        int i = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return i > 0 ? c[..(i + 4)] : c;
    }
}
