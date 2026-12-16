using System.Diagnostics;
using Nilce.Core.Security;

namespace Nilce.Core.Files;

/// <summary>What a file scan is doing right now. Percent is null while the total is still being counted.</summary>
public sealed record FileScanProgress(string Phase, string CurrentPath, long Files, long Directories, long TotalFiles, double? Percent, long Analysed, TimeSpan Elapsed);

/// <summary>Counts and throttles progress so the screen can show real numbers without being flooded.</summary>
public sealed class ScanMeter
{
    private readonly IProgress<FileScanProgress>? _progress;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _lastReport = -1000;

    public ScanMeter(IProgress<FileScanProgress>? progress) => _progress = progress;

    public string Phase { get; set; } = "";
    public string Current { get; set; } = "";
    public long Files { get; set; }
    public long Directories { get; set; }
    public long Total { get; set; }
    public long Analysed { get; set; }
    public double? Percent { get; set; }

    public void Report(bool force = false)
    {
        if (_progress is null) return;
        long now = _clock.ElapsedMilliseconds;
        if (!force && now - _lastReport < 80) return;
        _lastReport = now;
        _progress.Report(new FileScanProgress(Phase, Current, Files, Directories, Total, Percent, Analysed, _clock.Elapsed));
    }

    public void Restart(string phase, long total)
    {
        Phase = phase; Files = 0; Directories = 0; Analysed = 0; Total = total; Current = ""; Percent = total > 0 ? 0 : null;
        Report(true);
    }

    public void FileDone()
    {
        Files++;
        if (Total > 0) Percent = Math.Min(100.0, Files * 100.0 / Total);
    }
}

/// <summary>Walks folders without following links, skipping what Windows will not let us read. Reports directories as it enters them.</summary>
public static class FileWalker
{
    public static IEnumerable<string> Files(IEnumerable<string> roots, Action<string>? onDirectory, CancellationToken ct)
    {
        var stack = new Stack<string>(roots.Where(Directory.Exists).Reverse());
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string dir = stack.Pop();
            onDirectory?.Invoke(dir);
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { files = Array.Empty<string>(); }
            foreach (var f in files) { ct.ThrowIfCancellationRequested(); yield return f; }
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir).ToList())
                {
                    try { if ((File.GetAttributes(sub) & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0) continue; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                    stack.Push(sub);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* unreadable folder */ }
        }
    }

    /// <summary>Quick pass that only counts files (matching <paramref name="accept"/>), so the real pass can show a true percentage.</summary>
    public static long Count(IEnumerable<string> roots, ScanMeter meter, CancellationToken ct, Func<string, bool>? accept = null)
    {
        long n = 0;
        foreach (var f in Files(roots, d => { meter.Directories++; meter.Current = d; meter.Report(); }, ct))
        {
            if (accept is null || accept(f)) { n++; meter.Files = n; }
        }
        meter.Report(true);
        return n;
    }
}

public sealed record FileScanOutcome(IReadOnlyList<SuspicionResult> Flagged, long FilesScanned, long DirectoriesScanned, long Analysed, TimeSpan Duration);

/// <summary>
/// File-level threat scan of risky folders (Downloads, Desktop, Temp, AppData...). Every file is visited and counted; programs and scripts are
/// analysed (digital signature plus the explainable heuristics). Flagged files still need a Microsoft Defender verdict.
/// </summary>
public static class FileThreatScan
{
    private static readonly HashSet<string> Analysable = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".scr", ".com", ".bat", ".cmd", ".vbs", ".js", ".jse", ".ps1", ".jar", ".msi", ".hta", ".dll" };

    public static FileScanOutcome Run(IEnumerable<string> roots, Func<string, (bool? Signed, string? Publisher)> signature, IProgress<FileScanProgress>? progress, CancellationToken ct)
    {
        var rootList = roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var meter = new ScanMeter(progress) { Phase = "Counting files" };
        meter.Report(true);
        long total = FileWalker.Count(rootList, meter, ct);
        long dirs = meter.Directories;
        meter.Restart("Scanning files", total);
        meter.Directories = 0;
        var flagged = new List<SuspicionResult>();
        string lastDir = "";
        foreach (var f in FileWalker.Files(rootList, d => { meter.Directories++; lastDir = d; }, ct))
        {
            meter.Current = f;
            string ext = Path.GetExtension(f);
            if (Analysable.Contains(ext) && !(ext.Equals(".dll", StringComparison.OrdinalIgnoreCase) && !IsDropZone(f)))
            {
                meter.Analysed++;
                bool isBinary = ext is ".exe" or ".dll" or ".scr" or ".com";
                var (signed, pub) = isBinary ? signature(f) : (null, null);
                var r = ThreatHeuristics.Analyze(new ExecutableInfo(Path.GetFileName(f), f, signed, pub, "File scan", null));
                if (r.Level >= SuspicionLevel.Medium) flagged.Add(r);
            }
            meter.FileDone();
            meter.Report();
        }
        meter.Percent = 100; meter.Current = lastDir; meter.Phase = "Finished";
        meter.Report(true);
        return new FileScanOutcome(flagged.OrderByDescending(x => x.Score).ToList(), meter.Files, meter.Directories, meter.Analysed, TimeSpan.Zero);
    }

    // DLLs are only analysed where droppers leave them; application folders hold thousands of legitimate ones.
    private static bool IsDropZone(string p)
    {
        string l = p.ToLowerInvariant();
        return l.Contains(@"\temp\") || l.Contains(@"\downloads\") || l.Contains(@"\desktop\") || l.Contains(@"\users\public\");
    }
}
