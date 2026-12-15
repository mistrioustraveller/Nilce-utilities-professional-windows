namespace Nilce.Core.Cleanup;

public enum CleanupRisk { Safe, Review }

/// <summary>A place NILCE may look for removable files. Only files strictly inside <see cref="Root"/> are ever touched.</summary>
public sealed record CleanupLocation(string Id, string Title, string Explanation, string Root, CleanupRisk Risk, TimeSpan MinAge, bool Recursive = true);

public sealed record CleanupCandidate(string Path, long Bytes, DateTime LastWriteUtc);

public sealed class CleanupScanResult
{
    public CleanupScanResult(CleanupLocation location, IReadOnlyList<CleanupCandidate> items)
    {
        Location = location;
        Items = items;
        TotalBytes = items.Sum(i => i.Bytes);
    }
    public CleanupLocation Location { get; }
    public IReadOnlyList<CleanupCandidate> Items { get; }
    public long TotalBytes { get; }
}

public sealed record CleanupOutcome(string LocationId, int Deleted, int Skipped, long BytesFreed, IReadOnlyList<string> Errors);

/// <summary>
/// Finds and removes cache/temp files. Nothing is deleted by scanning; deletion only happens for
/// locations the caller passes in after the user approved them. Files in use are skipped, links are
/// never followed, and every path is re-checked to be inside the approved root.
/// </summary>
public static class CleanupEngine
{
    public static CleanupScanResult Scan(CleanupLocation loc, CancellationToken ct, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var items = new List<CleanupCandidate>();
        if (!Directory.Exists(loc.Root)) return new CleanupScanResult(loc, items);
        var opts = new EnumerationOptions
        {
            RecurseSubdirectories = loc.Recursive,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
        };
        foreach (var f in new DirectoryInfo(loc.Root).EnumerateFiles("*", opts))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (now - f.LastWriteTimeUtc < loc.MinAge) continue;
                items.Add(new CleanupCandidate(f.FullName, f.Length, f.LastWriteTimeUtc));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return new CleanupScanResult(loc, items);
    }

    public static CleanupOutcome Delete(CleanupScanResult scan, CancellationToken ct)
    {
        string root = Path.GetFullPath(scan.Location.Root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        int deleted = 0, skipped = 0; long freed = 0;
        var errors = new List<string>();
        foreach (var c in scan.Items)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                string full = Path.GetFullPath(c.Path);
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { skipped++; errors.Add($"Refused (outside approved folder): {c.Path}"); continue; }
                var info = new FileInfo(full);
                if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) { skipped++; continue; }
                long size = info.Length;
                info.Delete();
                deleted++; freed += size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skipped++; // in use or protected: leave it alone
            }
        }
        // Remove folders that became empty, but never the root itself.
        TryRemoveEmptyDirs(scan.Location.Root);
        return new CleanupOutcome(scan.Location.Id, deleted, skipped, freed, errors);
    }

    private static void TryRemoveEmptyDirs(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (var dir in Directory.EnumerateDirectories(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                     .OrderByDescending(d => d.Length))
        {
            try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
        }
    }
}
