using System.Diagnostics;
using System.Runtime.Versioning;
using Nilce.Core;
using Nilce.Core.Processes;

namespace Nilce.Windows.Modules;

/// <summary>Takes process snapshots; CPU % is computed from CPU time used between two snapshots.</summary>
[SupportedOSPlatform("windows")]
public sealed class ProcessSampler
{
    private readonly Dictionary<int, (TimeSpan Cpu, DateTime At)> _previous = new();

    public IReadOnlyList<ProcessRow> Sample()
    {
        var now = DateTime.UtcNow;
        var rows = new List<ProcessRow>();
        var seen = new HashSet<int>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    int id = p.Id;
                    seen.Add(id);
                    double cpu = 0;
                    try
                    {
                        var total = p.TotalProcessorTime;
                        if (_previous.TryGetValue(id, out var prev))
                        {
                            double secs = (now - prev.At).TotalSeconds;
                            if (secs > 0) cpu = Math.Clamp((total - prev.Cpu).TotalSeconds / secs / Environment.ProcessorCount * 100, 0, 100);
                        }
                        _previous[id] = (total, now);
                    }
                    catch (Exception) { /* access denied for protected processes */ }
                    string? desc = null;
                    try { desc = p.MainModule?.FileVersionInfo.FileDescription; } catch (Exception) { }
                    rows.Add(new ProcessRow(id, p.ProcessName, Math.Round(cpu, 1), p.WorkingSet64, desc, ProcessRules.IsProtected(p.ProcessName, id)));
                }
                catch (Exception) { /* process exited */ }
            }
        }
        foreach (var gone in _previous.Keys.Where(k => !seen.Contains(k)).ToList()) _previous.Remove(gone);
        return rows;
    }

    /// <summary>Ends a process after a user confirmation in the UI. Returns null on success or an error message.</summary>
    public static string? End(ProcessRow row)
    {
        if (row.IsProtected) return "This process is protected because Windows or security software depends on it.";
        try
        {
            using var p = Process.GetProcessById(row.Id);
            if (!string.Equals(p.ProcessName, row.Name, StringComparison.OrdinalIgnoreCase)) return "The process list changed. Refresh and try again.";
            p.Kill();
            bool exited = p.WaitForExit(5000);
            Log.Info($"Ended process {row.Name} ({row.Id}); exited={exited}");
            return exited ? null : "Windows did not end the process in time.";
        }
        catch (ArgumentException) { return null; } // already gone
        catch (Exception ex) { return ex.Message; }
    }
}
