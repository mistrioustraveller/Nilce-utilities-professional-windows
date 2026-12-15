using System.Net;
using System.Text;
using System.Text.Json;
using Nilce.Core.Models;
using Nilce.Core.Scanning;

namespace Nilce.Core.DeepScan;

public sealed record DeepScanResult(
    string AppVersion,
    DateTime StartedAt,
    MachineInfo? Machine,
    ScanResult Scan,
    IReadOnlyList<Proposal> Proposals,
    IReadOnlyList<string> NotRun);

/// <summary>Saves a full record of every problem found and its proposed repair: HTML, plain text and JSON.</summary>
public static class DeepScanReport
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public static string ToJson(DeepScanResult r) => JsonSerializer.Serialize(r, Json);

    public static string ToText(DeepScanResult r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("NILCE PROFESSIONAL - DEEP SCAN REPORT");
        sb.AppendLine($"Date: {r.StartedAt:yyyy-MM-dd HH:mm}   Duration: {r.Scan.Duration.TotalMinutes:0.0} min   Version: {r.AppVersion}");
        if (r.Machine is { } m) sb.AppendLine($"Computer: {m.ComputerName} | {m.OsDescription} | {m.ProcessorName} | {m.TotalMemoryBytes / 1073741824.0:0.0} GB RAM");
        sb.AppendLine($"Checks completed: {r.Scan.ChecksCompleted}/{r.Scan.ChecksTotal}   Problems with a proposal: {r.Proposals.Count}");
        sb.AppendLine("Malware verdicts come from Microsoft Defender. NILCE is not an antivirus.");
        sb.AppendLine();
        int i = 0;
        foreach (var p in r.Proposals)
        {
            sb.AppendLine($"{++i}. [{p.Severity}] {p.Problem}");
            sb.AppendLine($"   Found: {p.Detail}");
            sb.AppendLine($"   Proposed repair: {p.ProposedFix}");
            sb.AppendLine($"   Risk: {p.Risk}{(p.NeedsAdmin ? " | needs administrator" : "")}");
            sb.AppendLine();
        }
        if (r.Proposals.Count == 0) sb.AppendLine("No problems needing action were found.");
        if (r.NotRun.Count > 0) { sb.AppendLine("NOT RUN (shown honestly):"); foreach (var n in r.NotRun) sb.AppendLine(" - " + n); }
        sb.AppendLine();
        sb.AppendLine("Healthy and informational results:");
        foreach (var f in r.Scan.Findings.Where(f => f.Severity is Severity.Healthy or Severity.Information)) sb.AppendLine($" - {f.Title}: {f.Detail}");
        return sb.ToString();
    }

    public static string ToHtml(DeepScanResult r)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>NILCE Deep Scan Report</title><style>body{font-family:Segoe UI,Arial,sans-serif;background:#18283E;color:#F2F5FB;margin:0;padding:28px}h1{margin:0}.m{color:#8FA0BC}.c{background:#1F3556;border-radius:10px;padding:14px 18px;margin:12px 0;border-left:6px solid #92A8FF}.Critical{border-color:#C63D50}.AttentionRequired{border-color:#AD6C10}.OptimizationAvailable{border-color:#7654CE}.Unknown{border-color:#8FA0BC}b{color:#92A8FF}</style></head><body>");
        sb.Append($"<h1>NILCE Professional &ndash; Deep Scan Report</h1><p class=\"m\">{r.StartedAt:yyyy-MM-dd HH:mm} &middot; {r.Scan.Duration.TotalMinutes:0.0} min &middot; version {E(r.AppVersion)}");
        if (r.Machine is { } m) sb.Append($" &middot; {E(m.ComputerName)} &middot; {E(m.OsDescription)}");
        sb.Append($"</p><p>{r.Proposals.Count} problem(s) with a proposed repair. Malware verdicts come from Microsoft Defender; NILCE is not an antivirus.</p>");
        foreach (var p in r.Proposals)
            sb.Append($"<div class=\"c {p.Severity}\"><b>{E(p.Severity.ToString())}</b> &ndash; {E(p.Problem)}<br><span class=\"m\">{E(p.Detail)}</span><br><b>Proposed repair:</b> {E(p.ProposedFix)}<br><span class=\"m\">Risk: {E(p.Risk)}{(p.NeedsAdmin ? " &middot; needs administrator" : "")}</span></div>");
        if (r.NotRun.Count > 0) sb.Append("<h2>Not run</h2><ul>" + string.Concat(r.NotRun.Select(n => $"<li>{E(n)}</li>")) + "</ul>");
        sb.Append("<h2>Healthy and informational</h2><ul>");
        foreach (var f in r.Scan.Findings.Where(f => f.Severity is Severity.Healthy or Severity.Information)) sb.Append($"<li>{E(f.Title)} <span class=\"m\">{E(f.Detail)}</span></li>");
        sb.Append("</ul></body></html>");
        return sb.ToString();
    }

    /// <summary>Writes .html, .txt and .json next to each other and returns the HTML path.</summary>
    public static string Save(DeepScanResult r, string directory)
    {
        Directory.CreateDirectory(directory);
        string stem = Path.Combine(directory, $"deep-scan-{r.StartedAt:yyyyMMdd-HHmmss}");
        File.WriteAllText(stem + ".html", ToHtml(r), new UTF8Encoding(false));
        File.WriteAllText(stem + ".txt", ToText(r), new UTF8Encoding(false));
        File.WriteAllText(stem + ".json", ToJson(r), new UTF8Encoding(false));
        return stem + ".html";
    }
}
