namespace Nilce.Core.Ai;

public sealed record Tip(string Title, string Why, string? ActionId, bool FromMeasurement);

/// <summary>
/// The AI advisor: personal coaching on using the PC and keeping it fast. Tips marked as measured come from this computer's real readings;
/// the rest are general good habits and say so. It never runs anything; actions are NILCE screens the user opens.
/// </summary>
public static class Advisor
{
    public static IReadOnlyList<Tip> Tips(AssistantContext c)
    {
        var tips = new List<Tip>();
        if (c.Live is { } live)
        {
            if (live.Memory.IsAvailable && live.Memory.Value.UsedPercent >= 80)
                tips.Add(new Tip($"Memory is {live.Memory.Value.UsedPercent:0}% used", "Close browser tabs and programs you are not using, or use Optimize PC > Memory. If it is always this high, more RAM is the real fix.", "nav:optimize", true));
            if (live.CpuUsagePercent.IsAvailable && live.CpuUsagePercent.Value >= 70)
                tips.Add(new Tip($"Processor is busy ({live.CpuUsagePercent.Value:0}%)", "Check Process Manager for the program using it; if it is idle-time heavy, close it.", "nav:processes", true));
            if (live.Drives.IsAvailable)
                foreach (var d in live.Drives.Value.Where(d => d.IsSystemDrive && d.FreePercent < 15))
                    tips.Add(new Tip($"Drive {d.Name} has only {d.FreePercent:0}% free", "Windows slows down when the system drive is nearly full. Clean junk, then review large and duplicate files. Keep at least 15% free.", "nav:cleanup", true));
            if (live.Uptime.IsAvailable && live.Uptime.Value.TotalDays >= 7)
                tips.Add(new Tip($"Your PC has not restarted in {live.Uptime.Value.TotalDays:0} days", "Restart weekly: it clears memory leaks and finishes updates.", null, true));
        }
        if (c.Status is { } st)
        {
            if (st.StartupItems.IsAvailable && st.StartupItems.Value.Count >= 8)
                tips.Add(new Tip($"{st.StartupItems.Value.Count} programs start with Windows", "Each one slows boot. Disable the ones you do not need (you can turn them back on).", "nav:startup", true));
            if (st.Defender.IsAvailable && st.Defender.Value.RealTimeProtectionEnabled == false)
                tips.Add(new Tip("Real-time protection is off", "Turn it on in Windows Security unless another antivirus is installed.", "nav:security", true));
            if (st.RestartPending.IsAvailable && st.RestartPending.Value)
                tips.Add(new Tip("Windows is waiting for a restart", "Save your work and restart to finish updates.", null, true));
        }
        if (c.TopProcesses.Count > 0 && c.TopProcesses[0].MemoryMb > 1500)
            tips.Add(new Tip($"{c.TopProcesses[0].Name} uses {c.TopProcesses[0].MemoryMb / 1024.0:0.0} GB of memory", "If you are not using it, close it. Browsers with many tabs are the usual cause.", "nav:processes", true));
        if (c.Suspicious.Any(s => s.Level >= Security.SuspicionLevel.Medium))
            tips.Add(new Tip("Some programs look suspicious", "Open Threat Check and scan them with Microsoft Defender before deciding.", "nav:threat", true));
        if (c.LastScan is null)
            tips.Add(new Tip("You have not run a scan in this session", "Run the Deep Scan once a month and the Smart Scan weekly; reports are saved so you can compare.", "nav:deepscan", false));

        // Habits that are good advice for any Windows PC (not measurements).
        tips.Add(new Tip("Keep Windows and your browser updated", "Updates fix security holes that malware uses.", null, false));
        tips.Add(new Tip("Back up important files", "Use an external drive or a cloud folder. A scan can repair Windows, not recover deleted photos.", null, false));
        tips.Add(new Tip("Be careful with downloads and email attachments", "Most infections start with a file the user opened. When unsure, scan it with Defender first (Threat Check).", "nav:threat", false));
        tips.Add(new Tip("Do not install 'PC booster' programs that promise miracles", "NILCE shows measured before and after numbers; be wary of tools that cannot.", null, false));
        return tips;
    }

    public static string Format(IReadOnlyList<Tip> tips)
    {
        var sb = new System.Text.StringBuilder("Here is my advice for your computer:\n");
        int i = 0;
        foreach (var t in tips.Where(t => t.FromMeasurement)) sb.AppendLine($"{++i}. {t.Title}. {t.Why}");
        if (i == 0) sb.AppendLine("Nothing urgent: I measured your CPU, memory, disk and startup and they look fine right now.");
        sb.AppendLine("\nGood habits for any PC (general advice, not measured):");
        foreach (var t in tips.Where(t => !t.FromMeasurement)) sb.AppendLine($"- {t.Title}. {t.Why}");
        return sb.ToString().TrimEnd();
    }
}
