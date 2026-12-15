namespace Nilce.Core.Network;

public sealed record LatencyStats(int Sent, int Received, double? MinMs, double? AvgMs, double? MaxMs, double? JitterMs)
{
    public double LossPercent => Sent == 0 ? 0 : (Sent - Received) * 100.0 / Sent;

    /// <summary>Round-trip times in ms; null entries are lost packets.</summary>
    public static LatencyStats From(IReadOnlyList<double?> samples)
    {
        var ok = samples.Where(s => s.HasValue).Select(s => s!.Value).ToList();
        if (ok.Count == 0) return new LatencyStats(samples.Count, 0, null, null, null, null);
        double jitter = ok.Count < 2 ? 0 : Enumerable.Range(1, ok.Count - 1).Average(i => Math.Abs(ok[i] - ok[i - 1]));
        return new LatencyStats(samples.Count, ok.Count, ok.Min(), ok.Average(), ok.Max(), jitter);
    }
}
