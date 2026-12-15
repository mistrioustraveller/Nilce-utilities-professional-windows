using System.Diagnostics;

namespace Nilce.Core.Scanning;

/// <summary>
/// Runs checks one after another, reporting real progress. A failing check produces an
/// "Unknown" finding instead of stopping the scan. Cancellation stops between or inside
/// checks and returns the findings gathered so far, marked as cancelled.
/// </summary>
public sealed class ScanEngine
{
    private int _running;

    public bool IsRunning => Volatile.Read(ref _running) == 1;

    public async Task<ScanResult> RunAsync(
        ScanMode mode,
        IReadOnlyList<IScanCheck> checks,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            throw new InvalidOperationException("A scan is already running.");

        var started = DateTime.Now;
        var sw = Stopwatch.StartNew();
        var findings = new List<Finding>();
        int completed = 0;
        bool cancelled = false;
        try
        {
            foreach (var check in checks)
            {
                if (cancellationToken.IsCancellationRequested) { cancelled = true; break; }
                progress?.Report(new ScanProgress(completed, checks.Count, check.DisplayName, sw.Elapsed, findings.Count));
                try
                {
                    var result = await check.RunAsync(cancellationToken).ConfigureAwait(false);
                    findings.AddRange(result);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    findings.Add(new Finding(check.Id, check.Category, Severity.Unknown,
                        $"{check.DisplayName}: could not be checked",
                        $"The check failed with: {ex.GetType().Name}: {ex.Message}",
                        "Run NILCE as administrator or try again later."));
                }
                completed++;
            }
            progress?.Report(new ScanProgress(completed, checks.Count, cancelled ? "Cancelled" : "Finished", sw.Elapsed, findings.Count));
            return new ScanResult(mode, started, sw.Elapsed, cancelled, completed, checks.Count, findings);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }
}
