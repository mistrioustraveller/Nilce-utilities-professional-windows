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

public class FileFinderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nilce-find-" + Guid.NewGuid());
    public FileFinderTests() { Directory.CreateDirectory(Path.Combine(_root, "a")); Directory.CreateDirectory(Path.Combine(_root, "b")); }
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private string Write(string rel, byte[] data) { var p = Path.Combine(_root, rel); File.WriteAllBytes(p, data); return p; }

    [Fact]
    public void Large_files_sorted_and_limited()
    {
        Write("a/small.bin", new byte[10]); Write("a/big.bin", new byte[5000]); Write("b/mid.bin", new byte[2000]);
        var res = Nilce.Core.Files.FileFinder.FindLarge(new[] { _root }, 1000, 5, null, CancellationToken.None);
        Assert.Equal(2, res.Count);
        Assert.EndsWith("big.bin", res[0].Path);
    }

    [Fact]
    public void Duplicates_need_identical_full_content()
    {
        var same = new byte[200_000]; new Random(1).NextBytes(same);
        Write("a/x.bin", same); Write("b/x-copy.bin", same);
        var almost = (byte[])same.Clone(); almost[^1] ^= 0xFF;   // same size and same first 64 KB, different tail
        Write("b/almost.bin", almost);
        var groups = Nilce.Core.Files.FileFinder.FindDuplicates(new[] { _root }, 1, null, CancellationToken.None);
        Assert.Single(groups);
        Assert.Equal(2, groups[0].Files.Count);
        Assert.Equal(200_000, groups[0].Wasted);
        Assert.DoesNotContain(groups[0].Files, f => f.Path.EndsWith("almost.bin"));
    }

    [Fact]
    public void Unique_files_are_not_reported() 
    {
        Write("a/1.bin", new byte[] { 1, 2, 3 }); Write("b/2.bin", new byte[] { 4, 5, 6 });
        Assert.Empty(Nilce.Core.Files.FileFinder.FindDuplicates(new[] { _root }, 1, null, CancellationToken.None));
    }
}

public class SecurityAssessTests
{
    private static RepairRunResult R(string t, int c = 0) => new(c, t, TimeSpan.FromSeconds(1), false, false);
    [Fact] public void Clean_scan() => Assert.Equal(RepairVerdict.Succeeded, Nilce.Core.Security.SecurityAssess.AssessScan(R("Scan starting...\nScan finished.\nScanning C:\\ found no threats.")).Verdict);
    [Fact] public void Threats_found_is_flagged() => Assert.Equal(RepairVerdict.SucceededWithWarnings, Nilce.Core.Security.SecurityAssess.AssessScan(R("Scan finished. Scanning found 2 threats.")).Verdict);
    [Fact] public void Failed_scan() => Assert.Equal(RepairVerdict.Failed, Nilce.Core.Security.SecurityAssess.AssessScan(R("error", 2)).Verdict);
    [Fact] public void Update_ok() => Assert.Equal(RepairVerdict.Succeeded, Nilce.Core.Security.SecurityAssess.AssessSignatureUpdate(R("Signature update started . . .\nSignature update finished. No errors")).Verdict);
}

public class ThreatHeuristicsTests
{
    private static Nilce.Core.Security.SuspicionResult A(string path, bool? signed, string source = "Process") =>
        Nilce.Core.Security.ThreatHeuristics.Analyze(new Nilce.Core.Security.ExecutableInfo(Path.GetFileName(path), path, signed, null, source, 1));

    [Fact] public void Signed_program_in_program_files_is_clean() => Assert.Equal(Nilce.Core.Security.SuspicionLevel.None, A(@"C:\Program Files\Foo\foo.exe", true).Level);
    [Fact] public void Unsigned_in_temp_is_medium_or_higher() => Assert.True(A(@"C:\Users\a\AppData\Local\Temp\setup.exe", false).Level >= Nilce.Core.Security.SuspicionLevel.Medium);
    [Fact] public void Fake_svchost_outside_windows_is_high() => Assert.Equal(Nilce.Core.Security.SuspicionLevel.High, A(@"C:\Users\a\AppData\Roaming\svchost.exe", false).Level);
    [Fact] public void Real_svchost_in_system32_is_clean() => Assert.Equal(Nilce.Core.Security.SuspicionLevel.None, A(@"C:\Windows\System32\svchost.exe", true).Level);
    [Fact] public void Double_extension_is_flagged() => Assert.Contains(A(@"C:\Users\a\Downloads\invoice.pdf.exe", false).Reasons, r => r.Contains("double"));
    [Fact] public void Unknown_signature_state_is_not_treated_as_unsigned() => Assert.Equal(Nilce.Core.Security.SuspicionLevel.None, A(@"C:\Program Files\Foo\foo.exe", null).Level);
    [Fact] public void Every_flag_comes_with_reasons() => Assert.All(new[] { A(@"C:\Users\a\Downloads\x.exe", false), A(@"C:\Users\a\AppData\Roaming\lsass.exe", false) }, r => Assert.NotEmpty(r.Reasons));
}

public class AssistantTests
{
    private static Nilce.Core.Models.LiveMetrics Live(double cpu, double memPct, double freePct) => new(
        DateTime.Now, Nilce.Core.Models.Reading<double>.Of(cpu), Nilce.Core.Models.Reading<double>.Unavailable("none"),
        Nilce.Core.Models.Reading<Nilce.Core.Models.MemoryReading>.Of(new Nilce.Core.Models.MemoryReading(1000, (ulong)(1000 - memPct * 10))),
        Nilce.Core.Models.Reading<IReadOnlyList<Nilce.Core.Models.LogicalDriveReading>>.Of(new[] { new Nilce.Core.Models.LogicalDriveReading("C:", "", "NTFS", 1000, (long)(freePct * 10), true) }),
        Nilce.Core.Models.Reading<Nilce.Core.Models.NetworkThroughput>.Unavailable("x"), Nilce.Core.Models.Reading<Nilce.Core.Models.BatteryReading>.Unavailable("x"),
        Nilce.Core.Models.Reading<TimeSpan>.Of(TimeSpan.FromDays(2)));

    [Fact]
    public void Slow_question_names_the_real_cause_with_evidence()
    {
        var ctx = new Nilce.Core.Ai.AssistantContext { Live = Live(20, 93, 50), TopProcesses = new[] { new Nilce.Core.Ai.ProcessUse("chrome", 5, 2048) } };
        var a = Nilce.Core.Ai.RuleAssistant.Answer("Why is my computer slow?", ctx);
        Assert.Contains("93%", a.Text);
        Assert.Contains("chrome", a.Text);
        Assert.Contains(a.Actions, x => x.Id == "nav:processes");
    }

    [Fact]
    public void Healthy_system_is_not_given_a_made_up_cause()
    {
        var ctx = new Nilce.Core.Ai.AssistantContext { Live = Live(10, 40, 60) };
        var a = Nilce.Core.Ai.RuleAssistant.Answer("why is it slow", ctx);
        Assert.Contains("could not find a clear cause", a.Text);
    }

    [Fact]
    public void Without_data_the_assistant_says_so()
    {
        var a = Nilce.Core.Ai.RuleAssistant.Answer("why does windows crash", new Nilce.Core.Ai.AssistantContext());
        Assert.Contains("do not have measurements", a.Text);
    }

    [Fact]
    public void Temperature_is_never_invented()
    {
        var a = Nilce.Core.Ai.RuleAssistant.Answer("is my cpu overheating", new Nilce.Core.Ai.AssistantContext { Live = Live(30, 40, 60) });
        Assert.Contains("cannot tell you the real temperature", a.Text);
    }

    [Fact]
    public void Known_stop_code_is_explained_from_text_in_a_screenshot()
    {
        var found = Nilce.Core.Ai.ErrorKnowledge.Find("Your PC ran into a problem. Stop code: CRITICAL_PROCESS_DIED  0x000000EF");
        Assert.Single(found);
        Assert.Equal("CRITICAL_PROCESS_DIED", found[0].Name);
    }

    [Fact]
    public void Unknown_text_matches_nothing() => Assert.Empty(Nilce.Core.Ai.ErrorKnowledge.Find("hello world 0x12345678"));

    [Fact]
    public void All_actions_are_from_the_allowlist()
    {
        foreach (var e in Nilce.Core.Ai.ErrorKnowledge.All)
            Assert.All(e.SuggestedActions, id => Assert.True(Nilce.Core.Ai.RuleAssistant.ActionLabels.ContainsKey(id), id));
    }

    [Fact]
    public async Task Ollama_unavailable_returns_null_not_an_exception()
    {
        var client = new Nilce.Core.Ai.OllamaClient(new HttpClient { Timeout = TimeSpan.FromSeconds(2) }, "http://127.0.0.1:1");
        Assert.Null(await client.ListModelsAsync(CancellationToken.None));
        Assert.Null(await client.ChatAsync("x", "q", "facts", null, CancellationToken.None));
    }
}

public class DeepScanTests
{
    private static Nilce.Core.Scanning.Finding F(string id, Nilce.Core.Scanning.Severity s, string title = "t") => new(id, Nilce.Core.Scanning.ScanCategory.Security, s, title, "d");

    [Fact]
    public void Healthy_and_information_findings_get_no_proposal()
    {
        var l = Nilce.Core.DeepScan.ProposalBuilder.ForAll(new[] { F("storage.space", Nilce.Core.Scanning.Severity.Healthy), F("memory.top", Nilce.Core.Scanning.Severity.Information) });
        Assert.Empty(l);
    }

    [Fact]
    public void Every_problem_gets_a_proposal_ordered_by_severity()
    {
        var l = Nilce.Core.DeepScan.ProposalBuilder.ForAll(new[]
        {
            F("storage.temp", Nilce.Core.Scanning.Severity.OptimizationAvailable), F("security.defender", Nilce.Core.Scanning.Severity.Critical, "Real-time protection is off"),
            F("whatever", Nilce.Core.Scanning.Severity.AttentionRequired), F("hardware.disk", Nilce.Core.Scanning.Severity.Unknown),
        });
        Assert.Equal(4, l.Count);
        Assert.Equal(Nilce.Core.Scanning.Severity.Critical, l[0].Severity);
        Assert.All(l, p => Assert.False(string.IsNullOrWhiteSpace(p.ProposedFix)));
        Assert.Equal(Nilce.Core.DeepScan.FixKind.Cleanup, l.First(p => p.CheckId == "storage.temp").Kind);
    }

    [Fact]
    public void Unknown_is_never_turned_into_a_fake_fix()
    {
        var p = Nilce.Core.DeepScan.ProposalBuilder.For(F("hardware.disk", Nilce.Core.Scanning.Severity.Unknown));
        Assert.Equal(Nilce.Core.DeepScan.FixKind.Manual, p.Kind);
    }

    [Fact]
    public void Malware_finding_is_handed_to_defender()
    {
        var p = Nilce.Core.DeepScan.ProposalBuilder.For(F("deep.malware", Nilce.Core.Scanning.Severity.Critical));
        Assert.Equal("defender:full", p.ActionId);
    }

    [Fact]
    public void Report_contains_every_problem_and_the_not_run_list_and_is_saved()
    {
        var scan = new Nilce.Core.Scanning.ScanResult(Nilce.Core.Scanning.ScanMode.Complete, DateTime.Now, TimeSpan.FromMinutes(2), false, 5, 6,
            new[] { F("deep.malware", Nilce.Core.Scanning.Severity.Critical, "Threat <b>found</b>") });
        var r = new Nilce.Core.DeepScan.DeepScanResult("1.0", DateTime.Now, null, scan, Nilce.Core.DeepScan.ProposalBuilder.ForAll(scan.Findings), new[] { "chkdsk: needs administrator" });
        string dir = Path.Combine(Path.GetTempPath(), "nilce-ds-" + Guid.NewGuid().ToString("N"));
        string html = Nilce.Core.DeepScan.DeepScanReport.Save(r, dir);
        Assert.True(File.Exists(html)); Assert.True(File.Exists(html[..^5] + ".txt")); Assert.True(File.Exists(html[..^5] + ".json"));
        string text = File.ReadAllText(html[..^5] + ".txt");
        Assert.Contains("Threat <b>found</b>", text); Assert.Contains("NOT RUN", text);
        Assert.DoesNotContain("<b>found</b>", File.ReadAllText(html)); // HTML is encoded
        Directory.Delete(dir, true);
    }

    [Theory]
    [InlineData(0, "The operation completed successfully.", Nilce.Core.Repair.RepairVerdict.Succeeded)]
    [InlineData(0, "", Nilce.Core.Repair.RepairVerdict.SucceededWithWarnings)]
    [InlineData(5, "Access denied", Nilce.Core.Repair.RepairVerdict.Failed)]
    public void Defrag_output_is_judged_honestly(int exit, string output, Nilce.Core.Repair.RepairVerdict expected)
        => Assert.Equal(expected, Nilce.Core.Optimize.OptimizeAssess.AssessDefrag(new(exit, output, TimeSpan.FromSeconds(1), false, false)).Verdict);
}

public class AdvisorTests
{
    [Fact]
    public void Advice_without_data_still_gives_general_habits_and_labels_them()
    {
        var tips = Nilce.Core.Ai.Advisor.Tips(new Nilce.Core.Ai.AssistantContext());
        Assert.Contains(tips, t => !t.FromMeasurement);
        string text = Nilce.Core.Ai.Advisor.Format(tips);
        Assert.Contains("not measured", text);
    }
}

public class DefenderThreatTests
{
    [Fact]
    public void Unrecognised_scan_message_is_not_a_threat()
    {
        var a = Nilce.Core.Security.SecurityAssess.AssessScan(new(0, "something unexpected", TimeSpan.Zero, false, false));
        Assert.False(Nilce.Core.Security.SecurityAssess.FoundThreats(a));
        var t = Nilce.Core.Security.SecurityAssess.AssessScan(new(2, "Scan finished. found 2 threats.", TimeSpan.Zero, false, false));
        Assert.True(Nilce.Core.Security.SecurityAssess.FoundThreats(t));
    }
}
