using Nilce.Core.Files;
using Xunit;

namespace Nilce.Core.Tests;

public class FileScanTests : IDisposable
{
    private readonly List<string> _made = new();
    public void Dispose() { foreach (var d in _made) { try { Directory.Delete(d, true); } catch (IOException) { } } }

    private sealed class Collect : IProgress<FileScanProgress>
    {
        public List<FileScanProgress> Items = new();
        public void Report(FileScanProgress v) { lock (Items) Items.Add(v); }
    }

    private string Make()
    {
        string root = Path.Combine(Path.GetTempPath(), "nilce-scan-" + Guid.NewGuid().ToString("N"), "Downloads");
        Directory.CreateDirectory(Path.Combine(root, "sub", "deeper"));
        File.WriteAllText(Path.Combine(root, "readme.txt"), "x");
        File.WriteAllText(Path.Combine(root, "sub", "photo.jpg"), "x");
        File.WriteAllText(Path.Combine(root, "sub", "deeper", "invoice.pdf.exe"), "x");
        File.WriteAllText(Path.Combine(root, "sub", "tool.exe"), "x");
        _made.Add(Path.GetDirectoryName(root)!);
        return root;
    }

    [Fact]
    public void ScanCountsFilesAndDirectoriesAndReachesOneHundredPercent()
    {
        string root = Make();
        var p = new Collect();
        var r = FileThreatScan.Run(new[] { root }, _ => (false, null), p, CancellationToken.None);
        Assert.Equal(4, r.FilesScanned);
        Assert.Equal(3, r.DirectoriesScanned);
        Assert.Equal(2, r.Analysed);
        Assert.Contains(r.Flagged, f => f.Item.Name == "invoice.pdf.exe");
        Assert.Equal(100, p.Items.Last().Percent);
        Assert.Contains(p.Items, x => x.Phase == "Counting files");
        Assert.Contains(p.Items, x => x.Phase == "Scanning files");
    }

    [Fact]
    public void SignedProgramIsNotFlagged()
    {
        string root = Make();
        var r = FileThreatScan.Run(new[] { root }, _ => (true, "Contoso"), null, CancellationToken.None);
        Assert.DoesNotContain(r.Flagged, f => f.Item.Name == "tool.exe");
    }

    [Fact]
    public void CancelStopsTheScan()
    {
        string root = Make();
        using var cts = new CancellationTokenSource(); cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => FileThreatScan.Run(new[] { root }, _ => (false, null), null, cts.Token));
    }

    [Fact]
    public void LargeFileSearchReportsProgress()
    {
        string root = Make();
        File.WriteAllBytes(Path.Combine(root, "big.bin"), new byte[2048]);
        var p = new Collect();
        var found = FileFinder.FindLargeWithProgress(new[] { root }, 1024, 10, p, CancellationToken.None);
        Assert.Single(found);
        Assert.Equal(100, p.Items.Last().Percent);
        Assert.Equal(5, p.Items.Last().Files);
    }
}
