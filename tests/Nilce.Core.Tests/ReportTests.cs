using Nilce.Core.Models;
using Nilce.Core.Reporting;
using Nilce.Core.Scanning;
using Xunit;

namespace Nilce.Core.Tests;

public class ReportTests
{
    [Fact]
    public void Html_escapes_content_and_lists_findings()
    {
        var scan = new ScanResult(ScanMode.Quick, DateTime.Now, TimeSpan.FromSeconds(2), false, 1, 1,
            new[] { new Finding("x", ScanCategory.Storage, Severity.Critical, "<script>alert(1)</script>", "d", "r") });
        var report = new DiagnosticReport("NILCE", "0.1.0", DateTime.Now, new MachineInfo("PC", "Windows", "10", "CPU", 4, 1), scan, null, null);
        var html = ReportWriter.ToHtml(report);
        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("Critical", html);
    }

    [Fact]
    public void Save_writes_html_and_json()
    {
        var dir = Path.Combine(Path.GetTempPath(), "nilce-test-" + Guid.NewGuid());
        var scan = new ScanResult(ScanMode.Quick, DateTime.Now, TimeSpan.Zero, false, 0, 0, Array.Empty<Finding>());
        var report = new DiagnosticReport("NILCE", "0.1.0", DateTime.Now, new MachineInfo("PC", "Windows", "10", "CPU", 4, 1), scan, null, null);
        var html = ReportWriter.Save(report, dir);
        Assert.True(File.Exists(html));
        Assert.True(File.Exists(Path.ChangeExtension(html, ".json")));
        Directory.Delete(dir, true);
    }
}
