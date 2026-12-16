using Nilce.Core.Ai;
using Nilce.Core.DeepScan;
using Xunit;

namespace Nilce.Core.Tests;

public class DoctorTests
{
    private static readonly AssistantContext Ctx = new();

    [Fact]
    public void SlowComputerGetsAPlan()
    {
        var r = DoctorEngine.Diagnose("my computer is very slow", Ctx);
        Assert.True(r.Recognised);
        Assert.False(r.Spanish);
        Assert.NotEmpty(r.Plan);
    }

    [Fact]
    public void SpanishInternetComplaintIsAnsweredInSpanishWithDnsFix()
    {
        var r = DoctorEngine.Diagnose("mi internet no carga las páginas", Ctx);
        Assert.True(r.Spanish);
        Assert.Contains(r.Plan, p => p.ActionId == "dns-flush" && p.Kind == FixKind.Repair);
    }

    [Fact]
    public void AdsPointToTheMalwareGuard()
    {
        var r = DoctorEngine.Diagnose("I get pop-up ads and my browser changed", Ctx);
        Assert.Contains(r.Plan, p => p.ActionId == "nav:aiguard");
    }

    [Fact]
    public void UnknownComplaintFallsBackToDeepScan()
    {
        var r = DoctorEngine.Diagnose("hello", Ctx);
        Assert.False(r.Recognised);
        Assert.Contains(r.Plan, p => p.ActionId == "nav:deepscan");
    }

    [Fact]
    public void OnlyAllowlistedRepairIdsAreProposed()
    {
        foreach (var text in new[] { "slow", "no internet", "blue screen crash", "virus", "disk full", "hot fan", "battery" })
            foreach (var p in DoctorEngine.Diagnose(text, Ctx).Plan.Where(p => p.Kind == FixKind.Repair))
                Assert.Contains(p.ActionId, new[] { "sfc", "dism-restore", "dns-flush", "winsock-reset", "chkdsk-scan" });
    }
}
