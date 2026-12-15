using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nilce.Core.Health;
using Nilce.Core.Models;
using Nilce.Core.Scanning;

namespace Nilce.Core.Reporting;

public sealed record DiagnosticReport(
    string Product,
    string Version,
    DateTime GeneratedAt,
    MachineInfo Machine,
    ScanResult Scan,
    ScoreResult? Health,
    ScoreResult? Performance);

public static class ReportWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string ToJson(DiagnosticReport report) => JsonSerializer.Serialize(report, JsonOptions);

    /// <summary>Writes JSON and HTML copies; returns the HTML path.</summary>
    public static string Save(DiagnosticReport report, string directory)
    {
        Directory.CreateDirectory(directory);
        string stem = $"NILCE-Scan-{report.GeneratedAt:yyyyMMdd-HHmmss}";
        File.WriteAllText(Path.Combine(directory, stem + ".json"), ToJson(report));
        string html = Path.Combine(directory, stem + ".html");
        File.WriteAllText(html, ToHtml(report), Encoding.UTF8);
        return html;
    }

    public static string ToHtml(DiagnosticReport r)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        static string Color(Severity s) => s switch
        {
            Severity.Healthy => "#087D69",
            Severity.Information => "#315CE7",
            Severity.OptimizationAvailable => "#7654CE",
            Severity.AttentionRequired => "#AD6C10",
            Severity.Critical => "#C63D50",
            _ => "#6B7280",
        };
        static string Label(Severity s) => s switch
        {
            Severity.OptimizationAvailable => "Optimization available",
            Severity.AttentionRequired => "Attention required",
            Severity.Unknown => "Unknown or unavailable",
            _ => s.ToString(),
        };
        static string Score(ScoreResult? s) => s?.Score is double v ? $"{v:0}/100{(s.LimitedData ? " (limited data)" : "")}" : "Unavailable";

        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>NILCE Diagnostic Report</title><style>")
          .Append("body{font-family:Segoe UI,Arial,sans-serif;background:#f5f7fb;color:#18283E;margin:0;padding:32px}")
          .Append("h1{margin:0;color:#18283E}.slogan{color:#7654CE;margin:4px 0 24px}")
          .Append(".card{background:#fff;border-radius:12px;padding:16px 20px;margin-bottom:16px;box-shadow:0 1px 3px rgba(0,0,0,.08)}")
          .Append("table{border-collapse:collapse;width:100%}td,th{text-align:left;padding:6px 8px;border-bottom:1px solid #e5e7eb;vertical-align:top}")
          .Append(".pill{color:#fff;border-radius:999px;padding:2px 10px;font-size:12px;white-space:nowrap}")
          .Append("</style></head><body>");
        sb.Append("<h1>NILCE Professional diagnostic report</h1><div class=\"slogan\">Renew. Protect. Perform.</div>");
        sb.Append("<div class=\"card\"><table>")
          .Append($"<tr><th>Computer</th><td>{E(r.Machine.ComputerName)}</td></tr>")
          .Append($"<tr><th>Windows</th><td>{E(r.Machine.OsDescription)} ({E(r.Machine.OsVersion)})</td></tr>")
          .Append($"<tr><th>Processor</th><td>{E(r.Machine.ProcessorName)}, {r.Machine.LogicalProcessors} logical processors</td></tr>")
          .Append($"<tr><th>Memory</th><td>{r.Machine.TotalMemoryBytes / Evaluators.Gb:0.0} GB</td></tr>")
          .Append($"<tr><th>Generated</th><td>{r.GeneratedAt:yyyy-MM-dd HH:mm:ss} by NILCE {E(r.Version)}</td></tr>")
          .Append($"<tr><th>Scan</th><td>{r.Scan.Mode} scan, {r.Scan.ChecksCompleted} of {r.Scan.ChecksTotal} checks, {r.Scan.Duration.TotalSeconds:0.0} s{(r.Scan.WasCancelled ? " (cancelled by user)" : "")}</td></tr>")
          .Append($"<tr><th>System health</th><td>{E(Score(r.Health))}</td></tr>")
          .Append($"<tr><th>Performance</th><td>{E(Score(r.Performance))}</td></tr>")
          .Append("</table></div>");

        sb.Append("<div class=\"card\"><h2>Findings and recommendations</h2><table><tr><th>Status</th><th>Finding</th><th>Details</th><th>Recommendation</th></tr>");
        foreach (var f in r.Scan.Prioritized)
            sb.Append($"<tr><td><span class=\"pill\" style=\"background:{Color(f.Severity)}\">{E(Label(f.Severity))}</span></td><td>{E(f.Title)}</td><td>{E(f.Detail)}</td><td>{E(f.Recommendation)}</td></tr>");
        sb.Append("</table></div>");

        foreach (var score in new[] { r.Health, r.Performance })
        {
            if (score is null) continue;
            sb.Append($"<div class=\"card\"><h2>How the {E(score.Name.ToLowerInvariant())} score was calculated</h2><table><tr><th>Criterion</th><th>Weight</th><th>Score</th><th>Measurement</th></tr>");
            foreach (var c in score.Criteria)
                sb.Append($"<tr><td>{E(c.Name)}</td><td>{c.Weight:0}</td><td>{(c.Score is double v ? v.ToString("0") : "Unavailable")}</td><td>{E(c.Detail)}</td></tr>");
            sb.Append("</table></div>");
        }
        sb.Append("</body></html>");
        return sb.ToString();
    }
}
