using Nilce.Core.Models;
using Nilce.Core.Scanning;
using Nilce.Core.Security;

namespace Nilce.Core.Ai;

public sealed record ProcessUse(string Name, double CpuPercent, double MemoryMb);

/// <summary>Everything the assistant is allowed to know: real readings and results from this computer, nothing else.</summary>
public sealed class AssistantContext
{
    public MachineInfo? Machine { get; init; }
    public LiveMetrics? Live { get; init; }
    public SystemStatus? Status { get; init; }
    public ScanResult? LastScan { get; init; }
    public IReadOnlyList<ProcessUse> TopProcesses { get; init; } = Array.Empty<ProcessUse>();
    public IReadOnlyList<SuspicionResult> Suspicious { get; init; } = Array.Empty<SuspicionResult>();
    public double? Health { get; init; }
    public double? Performance { get; init; }
}

public sealed record AssistantAction(string Id, string Label);

public sealed record AssistantAnswer(string Text, IReadOnlyList<string> Evidence, IReadOnlyList<AssistantAction> Actions);

/// <summary>
/// Deterministic troubleshooting based on measured data. It works offline, always. Actions are fixed
/// navigation or scan requests from an allowlist; the assistant never runs commands itself.
/// </summary>
public static class RuleAssistant
{
    public static readonly IReadOnlyDictionary<string, string> ActionLabels = new Dictionary<string, string>
    {
        ["scan"] = "Run Smart Scan", ["nav:processes"] = "Open Process Manager", ["nav:startup"] = "Open Startup Manager", ["nav:cleanup"] = "Open Junk Cleanup",
        ["nav:repair"] = "Open Windows Repair", ["nav:network"] = "Open Network Diagnostics", ["nav:security"] = "Open Security Center", ["nav:threat"] = "Open Threat Check",
        ["nav:performance"] = "Open Performance Center", ["nav:hardware"] = "Open Hardware", ["nav:apps"] = "Open Installed Apps", ["nav:files"] = "Open Large and Duplicate Files",
    };

    public static AssistantAction Action(string id) => new(id, ActionLabels.TryGetValue(id, out var l) ? l : id);

    public static AssistantAnswer Answer(string question, AssistantContext c)
    {
        string q = question.ToLowerInvariant();
        var known = ErrorKnowledge.Find(question);
        if (known.Count > 0) return ExplainErrors(known);

        if (Has(q, "slow", "lag", "sluggish", "performance", "freez")) return WhySlow(c);
        if (Has(q, "start", "boot") && Has(q, "long", "slow", "take", "startup", "boot")) return Startup(c);
        if (Has(q, "crash", "blue screen", "bsod", "restart", "shut down", "shutdown")) return Crashes(c);
        if (Has(q, "internet", "wifi", "wi-fi", "network", "connection", "disconnect")) return Network(c);
        if (Has(q, "memory", "ram")) return Memory(c);
        if (Has(q, "cpu", "overheat", "hot", "temperature", "fan")) return Cpu(c);
        if (Has(q, "game", "gaming", "fps")) return Gaming(c);
        if (Has(q, "suspicious", "virus", "malware", "hacked", "trojan", "spyware")) return Suspicious(c);
        if (Has(q, "disk", "storage", "space", "full")) return Storage(c);
        return Overview(c);
    }

    private static bool Has(string q, params string[] words) => words.Any(q.Contains);

    private static AssistantAnswer ExplainErrors(IReadOnlyList<KnownError> errors)
    {
        var text = new System.Text.StringBuilder();
        var actions = new List<AssistantAction>();
        var evidence = new List<string>();
        foreach (var e in errors)
        {
            text.AppendLine($"{e.Name} ({e.Code}): {e.Meaning}");
            text.AppendLine("Likely causes: " + string.Join("; ", e.LikelyCauses) + ".");
            text.AppendLine();
            evidence.Add($"Matched known error {e.Code} {e.Name}");
            actions.AddRange(e.SuggestedActions.Select(Action));
        }
        text.Append("These are common causes, not a diagnosis of your computer. Run a Smart Scan so I can check your own system.");
        actions.Add(Action("scan"));
        return new AssistantAnswer(text.ToString().Trim(), evidence, actions.DistinctBy(a => a.Id).ToList());
    }

    private static AssistantAnswer NoData(string topic) => new(
        $"I do not have measurements about {topic} yet. Run a Smart Scan and I will use the real results.", new[] { "No scan data available" }, new[] { Action("scan") });

    private static AssistantAnswer WhySlow(AssistantContext c)
    {
        var causes = new List<(int Weight, string Text, string Evidence, string? Action)>();
        if (c.Live?.Memory is { IsAvailable: true } m && m.Value.UsedPercent >= 85)
            causes.Add((90, $"Memory is {m.Value.UsedPercent:0}% full, so Windows is swapping to disk.", $"RAM used {m.Value.UsedPercent:0}%", "nav:processes"));
        if (c.Live?.CpuUsagePercent is { IsAvailable: true } cpu && cpu.Value >= 80)
            causes.Add((85, $"The processor is busy at {cpu.Value:0}%.", $"CPU {cpu.Value:0}%", "nav:processes"));
        var sys = c.Live?.Drives is { IsAvailable: true } d ? d.Value.FirstOrDefault(x => x.IsSystemDrive) : null;
        if (sys is not null && sys.FreePercent < 10)
            causes.Add((80, $"The system drive has only {sys.FreePercent:0}% free, which slows Windows and updates.", $"{sys.Name} {sys.FreePercent:0}% free", "nav:cleanup"));
        if (c.Status?.StartupItems is { IsAvailable: true } s && s.Value.Count > 15)
            causes.Add((60, $"{s.Value.Count} programs start with Windows and compete for resources.", $"{s.Value.Count} startup items", "nav:startup"));
        if (c.Status?.RestartPending is { IsAvailable: true, Value: true })
            causes.Add((50, "Windows is waiting for a restart to finish updates.", "Restart pending", null));
        if (c.Live?.Uptime is { IsAvailable: true } u && u.Value > TimeSpan.FromDays(14))
            causes.Add((40, $"The computer has not restarted for {(int)u.Value.TotalDays} days.", $"Uptime {(int)u.Value.TotalDays} days", null));
        if (c.Status?.PhysicalDisks is { IsAvailable: true } pd && pd.Value.Any(x => x.Health is DiskHealth.Warning or DiskHealth.Unhealthy))
            causes.Add((95, "A disk reports a health problem, which can make everything slow.", "Disk health warning", "nav:hardware"));
        if (c.Suspicious.Any(x => x.Level == SuspicionLevel.High))
            causes.Add((70, "Some programs look suspicious and may be using resources.", "Threat Check flagged items", "nav:threat"));

        if (c.Live is null && c.LastScan is null) return NoData("performance");
        if (causes.Count == 0)
            return new AssistantAnswer("I could not find a clear cause in the measurements I have. CPU, memory and disk space look fine right now. A slowdown that comes and goes may be caused by a specific program. Watch the Process Manager while it happens, or run a Smart Scan for a deeper check.",
                new[] { "No measured bottleneck" }, new[] { Action("nav:processes"), Action("scan") });
        var ordered = causes.OrderByDescending(x => x.Weight).ToList();
        string top = c.TopProcesses.Count > 0 ? $" The biggest memory users are {string.Join(", ", c.TopProcesses.Take(3).Select(p => $"{p.Name} ({p.MemoryMb:0} MB)"))}." : "";
        return new AssistantAnswer("Here is what the measurements show, most likely cause first:\n" + string.Join("\n", ordered.Select((x, i) => $"{i + 1}. {x.Text}")) + top,
            ordered.Select(x => x.Evidence).ToList(), ordered.Where(x => x.Action is not null).Select(x => Action(x.Action!)).DistinctBy(a => a.Id).ToList());
    }

    private static AssistantAnswer Startup(AssistantContext c)
    {
        if (c.Status?.StartupItems is not { IsAvailable: true } s) return NoData("startup");
        string note = s.Value.Count > 15 ? "That is a lot." : "That is a reasonable number.";
        return new AssistantAnswer($"{s.Value.Count} programs start with Windows. {note} Disabling ones you do not need shortens sign-in. You can re-enable them at any time. Uptime also matters: a pending restart or very long uptime can slow startup.",
            new[] { $"{s.Value.Count} startup items" }, new[] { Action("nav:startup") });
    }

    private static AssistantAnswer Crashes(AssistantContext c)
    {
        var events = c.LastScan?.Findings.Where(f => f.CheckId.StartsWith("stability")).ToList();
        if (events is null || events.Count == 0) return NoData("crashes and system errors");
        return new AssistantAnswer("From the System and Application event logs of the last 7 days:\n" + string.Join("\n", events.Select(f => $"- {f.Title}. {f.Detail}")) +
            "\nUnexpected shutdowns often point to power, heat, drivers or failing hardware. Damaged system files are another common cause, so the repair check is a good next step.",
            events.Select(f => f.Title).ToList(), new[] { Action("nav:repair"), Action("nav:hardware") });
    }

    private static AssistantAnswer Network(AssistantContext c)
    {
        var f = c.LastScan?.Findings.Where(x => x.CheckId.StartsWith("network") || x.CheckId.StartsWith("net.")).ToList();
        string status = c.Status?.InternetConnected is { IsAvailable: true } i ? (i.Value ? "Windows reports an internet connection." : "Windows reports no internet connection.") : "";
        if ((f is null || f.Count == 0) && status == "") return NoData("your network");
        return new AssistantAnswer((status + "\n" + string.Join("\n", f?.Select(x => $"- {x.Title}. {x.Detail}") ?? Array.Empty<string>()) +
            "\nThe Network Diagnostics module measures router, DNS, latency, packet loss and Wi-Fi signal, which tells weak Wi-Fi apart from an internet provider problem.").Trim(),
            new[] { status }.Where(x => x != "").ToList(), new[] { Action("nav:network") });
    }

    private static AssistantAnswer Memory(AssistantContext c)
    {
        if (c.Live?.Memory is not { IsAvailable: true } m) return NoData("memory");
        string top = c.TopProcesses.Count > 0 ? string.Join(", ", c.TopProcesses.Take(5).Select(p => $"{p.Name} {p.MemoryMb:0} MB")) : "not measured yet";
        return new AssistantAnswer($"{m.Value.UsedPercent:0}% of memory is in use ({m.Value.UsedBytes / Evaluators.Gb:0.0} of {m.Value.TotalBytes / Evaluators.Gb:0.0} GB). Largest users: {top}. Closing a program you do not need frees its memory for real. NILCE does not use \"RAM cleaner\" tricks because they only make Windows reload data later.",
            new[] { $"RAM {m.Value.UsedPercent:0}% used" }, new[] { Action("nav:processes") });
    }

    private static AssistantAnswer Cpu(AssistantContext c)
    {
        var parts = new List<string>(); var ev = new List<string>();
        if (c.Live?.CpuUsagePercent is { IsAvailable: true } cpu) { parts.Add($"CPU use is {cpu.Value:0}%."); ev.Add($"CPU {cpu.Value:0}%"); }
        if (c.Status?.CpuTemperatureC is { IsAvailable: true } t) { parts.Add($"The temperature sensor reads {t.Value:0.#} °C."); ev.Add($"Temp {t.Value:0.#} C"); }
        else parts.Add("This computer does not expose a temperature sensor to Windows, so I cannot tell you the real temperature. Use your PC maker's tool or the BIOS for that.");
        if (c.TopProcesses.Count > 0) parts.Add("Busiest programs: " + string.Join(", ", c.TopProcesses.OrderByDescending(p => p.CpuPercent).Take(3).Select(p => $"{p.Name} {p.CpuPercent:0}%")) + ".");
        return new AssistantAnswer(string.Join(" ", parts), ev, new[] { Action("nav:processes"), Action("nav:hardware") });
    }

    private static AssistantAnswer Gaming(AssistantContext c)
    {
        string gpu = c.Live?.GpuUsagePercent is { IsAvailable: true } g ? $"GPU 3D use is {g.Value:0}%." : "GPU usage is not available on this system.";
        return new AssistantAnswer($"{gpu} The honest levers for gaming are: use the High performance power plan (the Performance Center can switch and measure it), close heavy background programs, keep free space on the system drive and update your graphics driver from the manufacturer. I will not promise a specific FPS gain.",
            new[] { gpu }, new[] { Action("nav:performance"), Action("nav:processes") });
    }

    private static AssistantAnswer Suspicious(AssistantContext c)
    {
        var flagged = c.Suspicious.Where(s => s.Level >= SuspicionLevel.Medium).ToList();
        if (c.Suspicious.Count == 0) return new AssistantAnswer("I have not analysed your programs yet. Threat Check looks at running and startup programs for suspicious traits and sends anything unusual to Microsoft Defender. NILCE is not an antivirus and cannot confirm malware itself.", new[] { "Threat Check not run" }, new[] { Action("nav:threat"), Action("nav:security") });
        if (flagged.Count == 0) return new AssistantAnswer("Threat Check found nothing unusual among running and startup programs. That is not proof of safety: a Microsoft Defender scan is the reliable check.", new[] { "No suspicious traits" }, new[] { Action("nav:security") });
        return new AssistantAnswer("Programs worth a second look:\n" + string.Join("\n", flagged.Take(6).Select(s => $"- {s.Item.Name}: {string.Join(" ", s.Reasons)}")) + "\nThese are warning signs, not proof. Scan them with Microsoft Defender before removing anything.",
            flagged.Select(s => s.Item.Name).ToList(), new[] { Action("nav:threat"), Action("nav:security") });
    }

    private static AssistantAnswer Storage(AssistantContext c)
    {
        var sys = c.Live?.Drives is { IsAvailable: true } d ? d.Value.FirstOrDefault(x => x.IsSystemDrive) : null;
        if (sys is null) return NoData("storage");
        return new AssistantAnswer($"The system drive {sys.Name} has {sys.FreeBytes / Evaluators.Gb:0.0} GB free of {sys.TotalBytes / Evaluators.Gb:0.0} GB ({sys.FreePercent:0}%). Junk Cleanup finds temporary and cache files; the file finders show the largest and duplicate files, which you can move to the Recycle Bin.",
            new[] { $"{sys.Name} {sys.FreePercent:0}% free" }, new[] { Action("nav:cleanup"), Action("nav:files") });
    }

    private static AssistantAnswer Overview(AssistantContext c)
    {
        var parts = new List<string>();
        if (c.Health is double h) parts.Add($"System health is {h:0}/100.");
        if (c.Performance is double p) parts.Add($"Performance is {p:0}/100.");
        var worst = c.LastScan?.Prioritized.Where(f => f.Severity is Severity.Critical or Severity.AttentionRequired).Take(3).ToList();
        if (worst is { Count: > 0 }) parts.Add("Top issues from your last scan: " + string.Join("; ", worst.Select(f => f.Title)) + ".");
        if (parts.Count == 0) return NoData("this computer");
        parts.Add("Ask me things like: why is my computer slow, why does Windows crash, why is my internet unstable, which programs use my memory, or paste a Windows error code.");
        return new AssistantAnswer(string.Join(" ", parts), new[] { "Overview from latest readings" }, new[] { Action("scan") });
    }
}
