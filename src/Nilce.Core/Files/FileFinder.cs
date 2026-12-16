using System.Security.Cryptography;

namespace Nilce.Core.Files;

public sealed record FoundFile(string Path, long Bytes, DateTime LastWriteUtc);

public sealed record DuplicateGroup(string Hash, long BytesEach, IReadOnlyList<FoundFile> Files)
{
    /// <summary>Space recovered if all but one copy is removed.</summary>
    public long Wasted => BytesEach * (Files.Count - 1);
}

/// <summary>Large-file and duplicate-file search. Read-only: it never deletes anything.</summary>
public static class FileFinder
{
    private static readonly EnumerationOptions Options = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
    };

    public static IReadOnlyList<FoundFile> FindLarge(IEnumerable<string> roots, long minBytes, int top, IProgress<string>? progress, CancellationToken ct)
    {
        var found = new List<FoundFile>();
        foreach (var root in roots.Where(Directory.Exists))
        {
            progress?.Report(root);
            foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", Options))
            {
                ct.ThrowIfCancellationRequested();
                try { if (f.Length >= minBytes) found.Add(new FoundFile(f.FullName, f.Length, f.LastWriteTimeUtc)); }
                catch (IOException) { }
            }
        }
        return found.OrderByDescending(f => f.Bytes).Take(top).ToList();
    }

    /// <summary>
    /// Finds identical files: group by size, then by a hash of the first 64 KB, then by a full SHA-256.
    /// Files are only reported as duplicates when the full hashes match.
    /// </summary>
    public static IReadOnlyList<DuplicateGroup> FindDuplicates(IEnumerable<string> roots, long minBytes, IProgress<string>? progress, CancellationToken ct)
    {
        var bySize = new Dictionary<long, List<FoundFile>>();
        foreach (var root in roots.Where(Directory.Exists))
        {
            progress?.Report($"Listing {root}");
            foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", Options))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (f.Length < minBytes) continue;
                    if (!bySize.TryGetValue(f.Length, out var list)) bySize[f.Length] = list = new();
                    list.Add(new FoundFile(f.FullName, f.Length, f.LastWriteTimeUtc));
                }
                catch (IOException) { }
            }
        }

        var groups = new List<DuplicateGroup>();
        foreach (var sameSize in bySize.Values.Where(l => l.Count > 1))
        {
            var byPartial = new Dictionary<string, List<FoundFile>>();
            foreach (var f in sameSize)
            {
                ct.ThrowIfCancellationRequested();
                string? h = TryHash(f.Path, 64 * 1024);
                if (h is null) continue;
                if (!byPartial.TryGetValue(h, out var l)) byPartial[h] = l = new();
                l.Add(f);
            }
            foreach (var cand in byPartial.Values.Where(l => l.Count > 1))
            {
                progress?.Report($"Comparing {Path.GetFileName(cand[0].Path)}");
                var byFull = new Dictionary<string, List<FoundFile>>();
                foreach (var f in cand)
                {
                    ct.ThrowIfCancellationRequested();
                    string? h = TryHash(f.Path, long.MaxValue);
                    if (h is null) continue;
                    if (!byFull.TryGetValue(h, out var l)) byFull[h] = l = new();
                    l.Add(f);
                }
                groups.AddRange(byFull.Where(kv => kv.Value.Count > 1).Select(kv => new DuplicateGroup(kv.Key, kv.Value[0].Bytes, kv.Value.OrderBy(x => x.LastWriteUtc).ToList())));
            }
        }
        return groups.OrderByDescending(g => g.Wasted).ToList();
    }


    /// <summary>Large-file search with a real percentage, the file being looked at, and file and folder counts.</summary>
    public static IReadOnlyList<FoundFile> FindLargeWithProgress(IEnumerable<string> roots, long minBytes, int top, IProgress<FileScanProgress>? progress, CancellationToken ct)
    {
        var rootList = roots.Where(Directory.Exists).ToList();
        var meter = new ScanMeter(progress) { Phase = "Counting files" };
        long total = FileWalker.Count(rootList, meter, ct);
        meter.Restart("Searching for large files", total);
        var found = new List<FoundFile>();
        foreach (var path in FileWalker.Files(rootList, _ => meter.Directories++, ct))
        {
            meter.Current = path;
            try { var fi = new FileInfo(path); if (fi.Length >= minBytes) { found.Add(new FoundFile(fi.FullName, fi.Length, fi.LastWriteTimeUtc)); meter.Analysed++; } }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            meter.FileDone(); meter.Report();
        }
        meter.Percent = 100; meter.Phase = "Finished"; meter.Report(true);
        return found.OrderByDescending(f => f.Bytes).Take(top).ToList();
    }

    /// <summary>Duplicate search with progress: listing is 0-60%, comparing (partial then full hashes) is 60-100%.</summary>
    public static IReadOnlyList<DuplicateGroup> FindDuplicatesWithProgress(IEnumerable<string> roots, long minBytes, IProgress<FileScanProgress>? progress, CancellationToken ct)
    {
        var rootList = roots.Where(Directory.Exists).ToList();
        var meter = new ScanMeter(progress) { Phase = "Counting files" };
        long total = FileWalker.Count(rootList, meter, ct);
        meter.Restart("Listing files", total);
        var bySize = new Dictionary<long, List<FoundFile>>();
        foreach (var path in FileWalker.Files(rootList, _ => meter.Directories++, ct))
        {
            meter.Current = path;
            try
            {
                var fi = new FileInfo(path);
                if (fi.Length >= minBytes)
                {
                    if (!bySize.TryGetValue(fi.Length, out var list)) bySize[fi.Length] = list = new();
                    list.Add(new FoundFile(fi.FullName, fi.Length, fi.LastWriteTimeUtc));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            meter.FileDone();
            meter.Percent = meter.Total > 0 ? meter.Files * 60.0 / meter.Total : 0;
            meter.Report();
        }

        var candidates = bySize.Values.Where(l => l.Count > 1).ToList();
        long toHash = candidates.Sum(l => (long)l.Count), hashed = 0;
        meter.Phase = "Comparing possible duplicates";
        var groups = new List<DuplicateGroup>();
        foreach (var sameSize in candidates)
        {
            var byPartial = new Dictionary<string, List<FoundFile>>();
            foreach (var f in sameSize)
            {
                ct.ThrowIfCancellationRequested();
                meter.Current = f.Path;
                string? h = TryHash(f.Path, 64 * 1024);
                hashed++;
                meter.Analysed = hashed;
                meter.Percent = 60 + (toHash > 0 ? hashed * 40.0 / (toHash * 2) : 0);
                meter.Report();
                if (h is null) continue;
                if (!byPartial.TryGetValue(h, out var l)) byPartial[h] = l = new();
                l.Add(f);
            }
            foreach (var cand in byPartial.Values.Where(l => l.Count > 1))
            {
                var byFull = new Dictionary<string, List<FoundFile>>();
                foreach (var f in cand)
                {
                    ct.ThrowIfCancellationRequested();
                    meter.Current = f.Path; meter.Report();
                    string? h = TryHash(f.Path, long.MaxValue);
                    if (h is null) continue;
                    if (!byFull.TryGetValue(h, out var l)) byFull[h] = l = new();
                    l.Add(f);
                }
                groups.AddRange(byFull.Where(kv => kv.Value.Count > 1).Select(kv => new DuplicateGroup(kv.Key, kv.Value[0].Bytes, kv.Value.OrderBy(x => x.LastWriteUtc).ToList())));
            }
        }
        meter.Percent = 100; meter.Phase = "Finished"; meter.Report(true);
        return groups.OrderByDescending(g => g.Wasted).ToList();
    }

    private static string? TryHash(string path, long maxBytes)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, FileOptions.SequentialScan);
            using var sha = SHA256.Create();
            var buf = new byte[81920];
            long remaining = maxBytes;
            int n;
            while (remaining > 0 && (n = fs.Read(buf, 0, (int)Math.Min(buf.Length, remaining))) > 0)
            {
                sha.TransformBlock(buf, 0, n, null, 0);
                remaining -= n;
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToHexString(sha.Hash!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
