using Nilce.Core.DeepScan;
using Nilce.Core.Scanning;
using Nilce.Core.Security;
using Xunit;

namespace Nilce.Core.Tests;

public class GuardTests
{
    private static GuardInput Empty(IReadOnlyList<SuspicionResult>? progs = null, string[]? hosts = null, bool proxy = false, string? server = null, TaskEntry[]? tasks = null, ServiceEntry[]? services = null, bool? rt = true, int threats = 0) =>
        new(progs ?? Array.Empty<SuspicionResult>(), hosts ?? Array.Empty<string>(), proxy, server, null, tasks ?? Array.Empty<TaskEntry>(), services ?? Array.Empty<ServiceEntry>(), rt, threats);

    [Fact]
    public void CleanComputerHasNoFindings()
    {
        var r = GuardEngine.Analyze(Empty(hosts: new[] { "# comment", "127.0.0.1 localhost" }));
        Assert.Empty(r.Proposals);
        Assert.Equal(100, r.Score);
    }

    [Fact]
    public void HostsBlockingSecuritySitesIsCriticalAndCleanable()
    {
        var lines = new[] { "127.0.0.1 localhost", "127.0.0.1 update.microsoft.com", "203.0.113.5 www.paypal.com", "# note" };
        var r = GuardEngine.Analyze(Empty(hosts: lines));
        Assert.Contains(r.Proposals, p => p.Kind == FixKind.CleanHosts && p.Severity == Severity.Critical);
        var kept = GuardEngine.CleanHosts(lines, out var removed);
        Assert.Equal(2, removed.Count);
        Assert.Equal(2, kept.Count);
    }

    [Fact]
    public void ProxyOnLocalhostNeedsAttention()
    {
        var r = GuardEngine.Analyze(Empty(proxy: true, server: "127.0.0.1:8888"));
        Assert.Contains(r.Proposals, p => p.Kind == FixKind.ResetProxy && p.Severity == Severity.AttentionRequired);
    }

    [Fact]
    public void HiddenPowerShellTaskIsCritical()
    {
        var r = GuardEngine.Analyze(Empty(tasks: new[] { new TaskEntry(@"\Updater", "powershell.exe -w hidden -enc AAAA") }));
        Assert.Contains(r.Proposals, p => p.CheckId == "guard.task" && p.Severity == Severity.Critical);
    }

    [Fact]
    public void KnownGoodTaskInAppDataIsNotFlagged()
    {
        var r = GuardEngine.Analyze(Empty(tasks: new[] { new TaskEntry(@"\GoogleUpdateTaskUser", @"C:\Users\a\AppData\Local\Google\Update\GoogleUpdate.exe /ua") }));
        Assert.Empty(r.Proposals);
    }

    [Fact]
    public void StalkerwareNameIsCritical()
    {
        var item = new ExecutableInfo("mSpy.exe", @"C:\Users\a\AppData\Roaming\mspy\mSpy.exe", false, null, "Process", 1);
        var s = ThreatHeuristics.Analyze(item);
        var r = GuardEngine.Analyze(Empty(progs: new[] { new SuspicionResult(item, 60, SuspicionLevel.Medium, s.Reasons) }));
        Assert.Contains(r.Proposals, p => p.CheckId == "guard.stalkerware" && p.Kind == FixKind.Quarantine);
    }

    [Fact]
    public void RealtimeOffAndThreatsLowerTheScore()
    {
        var r = GuardEngine.Analyze(Empty(rt: false, threats: 2));
        Assert.True(r.Score <= 40);
    }
}

public class GuardFalsePositiveTests
{
    [Fact]
    public void ProgramDataServicesLikeDefenderAreNotFlagged()
    {
        var input = new GuardInput(Array.Empty<SuspicionResult>(), Array.Empty<string>(), false, null, null, Array.Empty<TaskEntry>(),
            new[] { new ServiceEntry("MDCoreSvc", @"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18\MpDefenderCoreService.exe"), new ServiceEntry("nginx", @"C:\ProgramData\Chocolatey\lib\NSSM\tools\nssm.exe") }, true, 0);
        Assert.Empty(GuardEngine.Analyze(input).Proposals);
    }

    [Fact]
    public void AppDataServiceIsStillFlagged()
    {
        var input = new GuardInput(Array.Empty<SuspicionResult>(), Array.Empty<string>(), false, null, null, Array.Empty<TaskEntry>(),
            new[] { new ServiceEntry("evil", @"C:\Users\a\AppData\Roaming\x\svc.exe") }, true, 0);
        Assert.Single(GuardEngine.Analyze(input).Proposals);
    }
}
