using Nilce.Core.Scanning;
using Xunit;

namespace Nilce.Core.Tests;

public class ScanEngineTests
{
    private sealed class FakeCheck(string id, Func<CancellationToken, Task<IReadOnlyList<Finding>>> run) : IScanCheck
    {
        public string Id => id;
        public string DisplayName => id;
        public ScanCategory Category => ScanCategory.Storage;
        public Task<IReadOnlyList<Finding>> RunAsync(CancellationToken ct) => run(ct);
    }

    private static Task<IReadOnlyList<Finding>> Ok(string id) =>
        Task.FromResult<IReadOnlyList<Finding>>(new[] { new Finding(id, ScanCategory.Storage, Severity.Healthy, id, "d") });

    [Fact]
    public async Task Failing_check_becomes_unknown_finding_and_scan_continues()
    {
        var checks = new IScanCheck[]
        {
            new FakeCheck("a", _ => throw new InvalidOperationException("boom")),
            new FakeCheck("b", _ => Ok("b")),
        };
        var result = await new ScanEngine().RunAsync(ScanMode.Quick, checks, null, CancellationToken.None);
        Assert.Equal(2, result.ChecksCompleted);
        Assert.Equal(1, result.Count(Severity.Unknown));
        Assert.Equal(1, result.Count(Severity.Healthy));
    }

    [Fact]
    public async Task Cancellation_returns_partial_result_marked_cancelled()
    {
        using var cts = new CancellationTokenSource();
        var checks = new IScanCheck[]
        {
            new FakeCheck("a", _ => { cts.Cancel(); return Ok("a"); }),
            new FakeCheck("b", _ => Ok("b")),
        };
        var result = await new ScanEngine().RunAsync(ScanMode.Quick, checks, null, cts.Token);
        Assert.True(result.WasCancelled);
        Assert.Equal(1, result.ChecksCompleted);
    }

    [Fact]
    public async Task Progress_reports_every_check()
    {
        var reports = new List<ScanProgress>();
        var checks = new IScanCheck[] { new FakeCheck("a", _ => Ok("a")), new FakeCheck("b", _ => Ok("b")) };
        await new ScanEngine().RunAsync(ScanMode.Quick, checks, new Progress<ScanProgress>(reports.Add), CancellationToken.None);
        await Task.Delay(100);
        Assert.Contains(reports, p => p.CurrentOperation == "a");
        Assert.Contains(reports, p => p.CompletedChecks == 2);
    }

    [Fact]
    public async Task Second_concurrent_scan_is_rejected()
    {
        var gate = new TaskCompletionSource();
        var engine = new ScanEngine();
        var slow = new IScanCheck[] { new FakeCheck("slow", async _ => { await gate.Task; return await Ok("slow"); }) };
        var first = engine.RunAsync(ScanMode.Quick, slow, null, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.RunAsync(ScanMode.Quick, slow, null, CancellationToken.None));
        gate.SetResult();
        await first;
    }
}
