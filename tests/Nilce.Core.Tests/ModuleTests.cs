using System.Text;
using Nilce.Core.Cleanup;
using Nilce.Core.Network;
using Nilce.Core.Processes;
using Nilce.Core.Repair;
using Xunit;

namespace Nilce.Core.Tests;

public class CleanupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nilce-clean-" + Guid.NewGuid());
    public CleanupTests() { Directory.CreateDirectory(Path.Combine(_root, "sub")); }
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private CleanupLocation Loc(TimeSpan age) => new("t", "t", "e", _root, CleanupRisk.Safe, age);

    [Fact]
    public void Scan_lists_files_and_total_size_without_deleting()
    {
        File.WriteAllBytes(Path.Combine(_root, "a.tmp"), new byte[100]);
        File.WriteAllBytes(Path.Combine(_root, "sub", "b.tmp"), new byte[50]);
        var scan = CleanupEngine.Scan(Loc(TimeSpan.Zero), CancellationToken.None);
        Assert.Equal(2, scan.Items.Count);
        Assert.Equal(150, scan.TotalBytes);
        Assert.True(File.Exists(Path.Combine(_root, "a.tmp")));
    }

    [Fact]
    public void Scan_skips_recent_files_when_min_age_set()
    {
        File.WriteAllBytes(Path.Combine(_root, "new.tmp"), new byte[10]);
        var old = Path.Combine(_root, "old.tmp");
        File.WriteAllBytes(old, new byte[10]);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-5));
        var scan = CleanupEngine.Scan(Loc(TimeSpan.FromDays(1)), CancellationToken.None);
        Assert.Single(scan.Items);
        Assert.EndsWith("old.tmp", scan.Items[0].Path);
    }

    [Fact]
    public void Delete_removes_files_and_reports_bytes_freed()
    {
        File.WriteAllBytes(Path.Combine(_root, "a.tmp"), new byte[100]);
        var scan = CleanupEngine.Scan(Loc(TimeSpan.Zero), CancellationToken.None);
        var outcome = CleanupEngine.Delete(scan, CancellationToken.None);
        Assert.Equal(1, outcome.Deleted);
        Assert.Equal(100, outcome.BytesFreed);
        Assert.False(File.Exists(Path.Combine(_root, "a.tmp")));
        Assert.True(Directory.Exists(_root));
    }

    [Fact]
    public void Delete_refuses_paths_outside_the_approved_root()
    {
        var outside = Path.Combine(Path.GetTempPath(), "nilce-outside-" + Guid.NewGuid() + ".tmp");
        File.WriteAllBytes(outside, new byte[10]);
        try
        {
            var scan = new CleanupScanResult(Loc(TimeSpan.Zero), new[] { new CleanupCandidate(outside, 10, DateTime.UtcNow) });
            var outcome = CleanupEngine.Delete(scan, CancellationToken.None);
            Assert.Equal(0, outcome.Deleted);
            Assert.True(File.Exists(outside));
            Assert.NotEmpty(outcome.Errors);
        }
        finally { File.Delete(outside); }
    }

    [Fact]
    public void Delete_skips_files_that_are_in_use()
    {
        var path = Path.Combine(_root, "locked.tmp");
        using var fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        fs.WriteByte(1); fs.Flush();
        var scan = new CleanupScanResult(Loc(TimeSpan.Zero), new[] { new CleanupCandidate(path, 1, DateTime.UtcNow) });
        if (OperatingSystem.IsWindows())
        {
            var outcome = CleanupEngine.Delete(scan, CancellationToken.None);
            Assert.Equal(0, outcome.Deleted);
            Assert.Equal(1, outcome.Skipped);
        }
    }
}

public class RepairAssessmentTests
{
    private static RepairRunResult Run(string text, int code = 0, Encoding? enc = null) => new(code, text, TimeSpan.FromSeconds(1), false, false);

    [Fact] public void Sfc_clean() => Assert.Equal(RepairVerdict.Succeeded, RepairCatalog.AssessSfc(Run("Windows Resource Protection did not find any integrity violations.")).Verdict);
    [Fact] public void Sfc_repaired() => Assert.Equal(RepairVerdict.Succeeded, RepairCatalog.AssessSfc(Run("Windows Resource Protection found corrupt files and successfully repaired them.")).Verdict);
    [Fact] public void Sfc_unfixable_is_failure() => Assert.Equal(RepairVerdict.Failed, RepairCatalog.AssessSfc(Run("Windows Resource Protection found corrupt files but was unable to fix some of them.", 1)).Verdict);
    [Fact] public void Sfc_needs_admin() => Assert.Equal(RepairVerdict.Failed, RepairCatalog.AssessSfc(Run("You must be an administrator running a console session in order to use the sfc utility.", 1)).Verdict);
    [Fact] public void Sfc_output_with_nul_chars_is_still_understood() => Assert.Equal(RepairVerdict.Succeeded, RepairCatalog.AssessSfc(Run("W\0i\0ndows Resource Protection did not find any integrity violations.")).Verdict);
    [Fact] public void Process_launched_with_unknown_output_is_not_reported_as_plain_success() => Assert.Equal(RepairVerdict.SucceededWithWarnings, RepairCatalog.AssessSfc(Run("???")).Verdict);
    [Fact] public void Dism_nonzero_exit_is_failure() => Assert.Equal(RepairVerdict.Failed, RepairCatalog.AssessDism(Run("The operation completed successfully.", 87)).Verdict);
    [Fact] public void Dism_elevation_error() => Assert.Equal(RepairVerdict.Failed, RepairCatalog.AssessDism(Run("Error: 740\nElevated permissions are required to run DISM.", 740)).Verdict);
    [Fact] public void Dism_repairable_is_a_warning() => Assert.Equal(RepairVerdict.SucceededWithWarnings, RepairCatalog.AssessDism(Run("The component store is repairable.\nThe operation completed successfully.")).Verdict);
    [Fact] public void Dns_flush_needs_confirmation_text() => Assert.Equal(RepairVerdict.Succeeded, RepairCatalog.AssessDnsFlush(Run("Windows IP Configuration\nSuccessfully flushed the DNS Resolver Cache.")).Verdict);
    [Fact] public void Dns_flush_failure() => Assert.Equal(RepairVerdict.Failed, RepairCatalog.AssessDnsFlush(Run("Could not flush the DNS Resolver Cache: Function failed during execution.", 1)).Verdict);

    private sealed class FakeRunner(params RepairRunResult[] results) : IProcessRunner
    {
        private readonly Queue<RepairRunResult> _q = new(results);
        public List<string> Calls { get; } = new();
        public Task<RepairRunResult> RunAsync(string f, string a, TimeSpan t, IProgress<string>? o, CancellationToken ct) { Calls.Add($"{f} {a}"); return Task.FromResult(_q.Dequeue()); }
    }

    [Fact]
    public async Task Sfc_runs_verification_after_success()
    {
        var runner = new FakeRunner(Run("Windows Resource Protection found corrupt files and successfully repaired them."), Run("Windows Resource Protection did not find any integrity violations."));
        var report = await RepairRunner.RunAsync(RepairCatalog.Get("sfc"), runner, null, CancellationToken.None);
        Assert.Equal(2, runner.Calls.Count);
        Assert.Contains("/verifyonly", runner.Calls[1]);
        Assert.Equal(RepairVerdict.Succeeded, report.Verification!.Verdict);
    }

    [Fact]
    public async Task Failed_repair_is_not_verified_and_not_reported_as_success()
    {
        var runner = new FakeRunner(Run("could not perform the requested operation", 1));
        var report = await RepairRunner.RunAsync(RepairCatalog.Get("sfc"), runner, null, CancellationToken.None);
        Assert.Single(runner.Calls);
        Assert.Equal(RepairVerdict.Failed, report.Assessment.Verdict);
        Assert.Null(report.Verification);
    }

    [Fact]
    public void Only_allowlisted_system_tools_are_defined()
    {
        var allowed = new[] { "sfc.exe", "dism.exe", "chkdsk.exe", "ipconfig.exe", "netsh.exe" };
        Assert.All(RepairCatalog.All, o => Assert.Contains(o.FileName, allowed));
    }
}

public class MiscModuleTests
{
    [Theory]
    [InlineData("lsass", 800, true)]
    [InlineData("csrss.exe", 700, true)]
    [InlineData("svchost", 1000, true)]
    [InlineData("anything", 4, true)]
    [InlineData("notepad", 5000, false)]
    public void Protected_process_rules(string name, int pid, bool expected) => Assert.Equal(expected, ProcessRules.IsProtected(name, pid));

    [Fact]
    public void Latency_stats_with_loss()
    {
        var s = LatencyStats.From(new double?[] { 10, null, 20, 30 });
        Assert.Equal(4, s.Sent); Assert.Equal(3, s.Received);
        Assert.Equal(25, s.LossPercent);
        Assert.Equal(20, s.AvgMs);
        Assert.Equal(10, s.MinMs); Assert.Equal(30, s.MaxMs);
        Assert.Equal(10, s.JitterMs);
    }

    [Fact]
    public void Latency_stats_all_lost()
    {
        var s = LatencyStats.From(new double?[] { null, null });
        Assert.Null(s.AvgMs);
        Assert.Equal(100, s.LossPercent);
    }
}
