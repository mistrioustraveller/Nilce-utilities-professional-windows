using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.Versioning;
using System.ServiceProcess;
using Nilce.Core;
using Nilce.Core.Models;
using Nilce.Core.Scanning;

namespace Nilce.Windows.Checks;

/// <summary>Adapter so a check can be written as a lambda.</summary>
internal sealed class DelegateCheck(string id, string name, ScanCategory category, Func<CancellationToken, Task<IReadOnlyList<Finding>>> run) : IScanCheck
{
    public string Id => id;
    public string DisplayName => name;
    public ScanCategory Category => category;
    public Task<IReadOnlyList<Finding>> RunAsync(CancellationToken ct) => run(ct);
}

[SupportedOSPlatform("windows")]
public static class WindowsChecks
{
    /// <summary>The Quick Scan check list. Every check reads live data from this computer.</summary>
    public static IReadOnlyList<IScanCheck> QuickScan(ISystemProbe probe)
    {
        // The slow status is read once and shared by the checks that need it.
        Task<SystemStatus>? statusTask = null;
        Task<SystemStatus> Status(CancellationToken ct) => statusTask ??= probe.ReadStatusAsync(ct);

        return new IScanCheck[]
        {
            new DelegateCheck("storage.space", "Checking free space on drives", ScanCategory.Storage, ct =>
            {
                var drives = probe.SampleLive().Drives;
                if (!drives.IsAvailable) return One(Unknown("storage.space", ScanCategory.Storage, "Drive space", drives.UnavailableReason));
                return Task.FromResult<IReadOnlyList<Finding>>(drives.Value.Select(Evaluators.FreeSpace).ToList());
            }),
            new DelegateCheck("hardware.disk", "Reading disk health", ScanCategory.Hardware, async ct =>
            {
                var s = await Status(ct);
                if (!s.PhysicalDisks.IsAvailable) return new[] { Unknown("hardware.disk", ScanCategory.Hardware, "Disk health", s.PhysicalDisks.UnavailableReason) };
                return s.PhysicalDisks.Value.Select(Evaluators.Disk).ToList();
            }),
            new DelegateCheck("memory.pressure", "Measuring memory use", ScanCategory.Memory, ct =>
            {
                var m = probe.SampleLive().Memory;
                if (!m.IsAvailable) return One(Unknown("memory.pressure", ScanCategory.Memory, "Memory", m.UnavailableReason));
                var findings = new List<Finding> { Evaluators.Memory(m.Value) };
                findings.Add(TopProcesses());
                return Task.FromResult<IReadOnlyList<Finding>>(findings);
            }),
            new DelegateCheck("security.defender", "Checking Microsoft Defender", ScanCategory.Security, async ct =>
            {
                var s = await Status(ct);
                if (!s.Defender.IsAvailable) return new[] { Unknown("security.defender", ScanCategory.Security, "Microsoft Defender", s.Defender.UnavailableReason) };
                return Evaluators.Defender(s.Defender.Value).ToList();
            }),
            new DelegateCheck("security.firewall", "Checking Windows Firewall", ScanCategory.Security, async ct =>
            {
                var s = await Status(ct);
                if (!s.Firewall.IsAvailable) return new[] { Unknown("security.firewall", ScanCategory.Security, "Windows Firewall", s.Firewall.UnavailableReason) };
                return new[] { Evaluators.Firewall(s.Firewall.Value) };
            }),
            new DelegateCheck("security.services", "Checking essential Windows services", ScanCategory.Security, ct => Task.Run(() => (IReadOnlyList<Finding>)ServiceFindings(), ct)),
            new DelegateCheck("performance.startup", "Reviewing startup programs", ScanCategory.Applications, async ct =>
            {
                var s = await Status(ct);
                if (!s.StartupItems.IsAvailable) return new[] { Unknown("performance.startup", ScanCategory.Applications, "Startup programs", s.StartupItems.UnavailableReason) };
                return new[] { Evaluators.StartupCount(s.StartupItems.Value.Count) };
            }),
            new DelegateCheck("storage.temp", "Measuring temporary files", ScanCategory.Storage, ct => Task.Run(() =>
            {
                long bytes = 0; int files = 0;
                foreach (var dir in new[] { Path.GetTempPath(), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp") }.Distinct(StringComparer.OrdinalIgnoreCase))
                    Measure(dir, ref bytes, ref files, ct);
                return (IReadOnlyList<Finding>)new[] { Evaluators.TempFiles(bytes, files) };
            }, ct)),
            new DelegateCheck("stability.events", "Reading the System event log", ScanCategory.Stability, ct => Task.Run(() => (IReadOnlyList<Finding>)new[] { SystemEvents(ct) }, ct)),
            new DelegateCheck("stability.crashes", "Looking for application crashes", ScanCategory.Stability, ct => Task.Run(() => (IReadOnlyList<Finding>)new[] { AppCrashes(ct) }, ct)),
            new DelegateCheck("os.restart", "Checking for pending restarts", ScanCategory.OperatingSystem, async ct =>
            {
                var s = await Status(ct);
                var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
                if (!s.RestartPending.IsAvailable) return new[] { Unknown("os.restart", ScanCategory.OperatingSystem, "Pending restart", s.RestartPending.UnavailableReason) };
                return new[] { Evaluators.Uptime(up, s.RestartPending.Value) };
            }),
            new DelegateCheck("network.internet", "Testing internet connectivity", ScanCategory.Network, async ct =>
            {
                var s = await Status(ct);
                if (!s.InternetConnected.IsAvailable) return new[] { Unknown("network.internet", ScanCategory.Network, "Internet", s.InternetConnected.UnavailableReason) };
                return new[]
                {
                    s.InternetConnected.Value
                        ? new Finding("network.internet", ScanCategory.Network, Severity.Healthy, "Connected to the internet", "The Windows connectivity test succeeded.")
                        : new Finding("network.internet", ScanCategory.Network, Severity.AttentionRequired, "No internet connection",
                            "The Windows connectivity test (msftconnecttest.com) did not succeed.", "Check your Wi-Fi or cable, then restart the router."),
                };
            }),
            new DelegateCheck("hardware.battery", "Checking battery", ScanCategory.Hardware, ct =>
            {
                var b = probe.SampleLive().Battery;
                if (!b.IsAvailable) return One(Unknown("hardware.battery", ScanCategory.Hardware, "Battery", b.UnavailableReason));
                if (!b.Value.Present) return One(new Finding("hardware.battery", ScanCategory.Hardware, Severity.Information, "No battery", "This computer runs on mains power."));
                var pct = b.Value.ChargePercent is int p ? $"{p}%" : "unknown charge";
                var sev = b.Value.ChargePercent is < 15 && !b.Value.OnAcPower ? Severity.AttentionRequired : Severity.Healthy;
                return One(new Finding("hardware.battery", ScanCategory.Hardware, sev, $"Battery at {pct}",
                    b.Value.OnAcPower ? (b.Value.Charging ? "Plugged in and charging." : "Plugged in.") : "Running on battery.",
                    sev == Severity.AttentionRequired ? "Plug in your charger." : null));
            }),
        };
    }

    private static Task<IReadOnlyList<Finding>> One(Finding f) => Task.FromResult<IReadOnlyList<Finding>>(new[] { f });

    private static Finding Unknown(string id, ScanCategory cat, string what, string? reason) =>
        new(id, cat, Severity.Unknown, $"{what}: unavailable", reason ?? "This information could not be read on this computer.");

    private static Finding TopProcesses()
    {
        var procs = Process.GetProcesses();
        try
        {
            var top = procs
                .Select(p => { try { return (Name: p.ProcessName, Ws: p.WorkingSet64); } catch { return (Name: p.ProcessName, Ws: 0L); } })
                .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Name: g.Key, Ws: g.Sum(x => x.Ws), Count: g.Count()))
                .OrderByDescending(x => x.Ws).Take(5)
                .Select(x => $"{x.Name}{(x.Count > 1 ? $" ×{x.Count}" : "")} {x.Ws / 1048576.0:0} MB");
            return new Finding("memory.top", ScanCategory.Memory, Severity.Information, "Largest memory users", string.Join(", ", top) + ".");
        }
        finally
        {
            foreach (var p in procs) p.Dispose();
        }
    }

    private static List<Finding> ServiceFindings()
    {
        var wanted = new (string Name, string Label)[]
        {
            ("WinDefend", "Microsoft Defender Antivirus Service"),
            ("mpssvc", "Windows Defender Firewall"),
            ("EventLog", "Windows Event Log"),
            ("Dnscache", "DNS Client"),
        };
        var findings = new List<Finding>();
        foreach (var (name, label) in wanted)
        {
            try
            {
                using var sc = new ServiceController(name);
                var status = sc.Status;
                findings.Add(status == ServiceControllerStatus.Running
                    ? new Finding("security.services", ScanCategory.Security, Severity.Healthy, $"{label} is running", $"Service '{name}' is running.")
                    : new Finding("security.services", ScanCategory.Security, Severity.AttentionRequired, $"{label} is not running",
                        $"Service '{name}' is {status}.", "Restart your computer. If it stays stopped, use the Windows Repair Center."));
            }
            catch (InvalidOperationException)
            {
                findings.Add(new Finding("security.services", ScanCategory.Security, Severity.Information, $"{label} is not installed",
                    $"Service '{name}' does not exist on this computer (it may be replaced by other security software)."));
            }
        }
        return findings;
    }

    private static void Measure(string dir, ref long bytes, ref int files, CancellationToken ct)
    {
        if (!Directory.Exists(dir)) return;
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", opts))
        {
            ct.ThrowIfCancellationRequested();
            try { bytes += f.Length; files++; } catch (IOException) { }
        }
    }

    private const long SevenDaysMs = 7L * 24 * 3600 * 1000;

    private static Finding SystemEvents(CancellationToken ct)
    {
        int critical = 0, errors = 0, shutdowns = 0;
        var sources = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var query = new EventLogQuery("System", PathType.LogName,
            $"*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= {SevenDaysMs}]]]");
        using var reader = new EventLogReader(query);
        int read = 0;
        for (var e = reader.ReadEvent(); e is not null && read < 5000; e = reader.ReadEvent(), read++)
        {
            using (e)
            {
                ct.ThrowIfCancellationRequested();
                if (e.Level == 1) critical++; else errors++;
                if (e.Id == 41 && e.ProviderName == "Microsoft-Windows-Kernel-Power") shutdowns++;
                var src = e.ProviderName ?? "Unknown";
                sources[src] = sources.GetValueOrDefault(src) + 1;
            }
        }
        var top = string.Join(", ", sources.OrderByDescending(kv => kv.Value).Take(3).Select(kv => $"{kv.Key} ({kv.Value})"));
        return Evaluators.SystemErrors(critical, errors, shutdowns, top);
    }

    private static Finding AppCrashes(CancellationToken ct)
    {
        var apps = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var query = new EventLogQuery("Application", PathType.LogName,
            $"*[System[Provider[@Name='Application Error'] and (EventID=1000) and TimeCreated[timediff(@SystemTime) <= {SevenDaysMs}]]]");
        using var reader = new EventLogReader(query);
        int total = 0;
        for (var e = reader.ReadEvent(); e is not null && total < 2000; e = reader.ReadEvent())
        {
            using (e)
            {
                ct.ThrowIfCancellationRequested();
                total++;
                string app = e.Properties.Count > 0 ? e.Properties[0].Value?.ToString() ?? "Unknown" : "Unknown";
                apps[app] = apps.GetValueOrDefault(app) + 1;
            }
        }
        var top = string.Join(", ", apps.OrderByDescending(kv => kv.Value).Take(3).Select(kv => $"{kv.Key} ({kv.Value})"));
        return Evaluators.AppCrashes(total, top);
    }
}
