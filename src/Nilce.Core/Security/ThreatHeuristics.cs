namespace Nilce.Core.Security;

public enum SuspicionLevel { None, Low, Medium, High }

public sealed record ExecutableInfo(string Name, string Path, bool? IsSigned, string? Publisher, string Source, int? ProcessId);

public sealed record SuspicionResult(ExecutableInfo Item, int Score, SuspicionLevel Level, IReadOnlyList<string> Reasons);

/// <summary>
/// Explainable rules that flag programs worth a second look. This is NOT malware detection: it cannot
/// recognise malware, it finds suspicious traits (unsigned, odd location, impersonating a Windows file)
/// and sends the file to Microsoft Defender for a real verdict. False positives are expected and each
/// result lists its reasons so the user can judge.
/// </summary>
public static class ThreatHeuristics
{
    private static readonly string[] SystemNames = { "svchost.exe", "lsass.exe", "csrss.exe", "winlogon.exe", "services.exe", "smss.exe", "explorer.exe", "taskhostw.exe", "dwm.exe", "wininit.exe" };
    private static readonly string[] UserWritableMarkers =
    {
        @"\appdata\local\temp\", @"\windows\temp\", @"\downloads\", @"\appdata\roaming\", @"\appdata\local\", @"\programdata\", @"\users\public\", @"\$recycle.bin\",
    };

    public static SuspicionResult Analyze(ExecutableInfo e)
    {
        int score = 0;
        var reasons = new List<string>();
        string path = (e.Path ?? "").Replace('/', '\\');
        string lower = path.ToLowerInvariant();
        string file = LastSegment(lower);

        bool inTempOrDownloads = lower.Contains(@"\appdata\local\temp\") || lower.Contains(@"\windows\temp\") || lower.Contains(@"\downloads\") || lower.Contains(@"\$recycle.bin\") || lower.Contains(@"\users\public\");
        bool inUserWritable = UserWritableMarkers.Any(lower.Contains);
        bool inWindowsDir = lower.StartsWith(@"c:\windows\system32\") || lower.StartsWith(@"c:\windows\syswow64\") || lower.StartsWith(@"c:\windows\") && !lower.Contains(@"\temp\");

        if (SystemNames.Contains(file) && !inWindowsDir && !lower.Contains(@"\windows\"))
        {
            score += 80;
            reasons.Add($"Named like the Windows file {file} but it is not running from the Windows folder.");
        }

        if (e.IsSigned == false)
        {
            if (inTempOrDownloads) { score += 50; reasons.Add("Not digitally signed and runs from a temporary or download folder."); }
            else if (inUserWritable) { score += 25; reasons.Add("Not digitally signed and runs from a user-writable folder."); }
            else { score += 8; reasons.Add("Not digitally signed."); }
        }
        else if (e.IsSigned is null && inTempOrDownloads)
        {
            score += 15; reasons.Add("Signature could not be checked and it runs from a temporary or download folder.");
        }

        if (HasDoubleExtension(file)) { score += 30; reasons.Add("Has a double file extension, a common disguise."); }
        if (LooksRandom(System.IO.Path.GetFileNameWithoutExtension(file)) && e.IsSigned != true) { score += 15; reasons.Add("Has a random-looking name."); }
        if (e.Source.StartsWith("Startup", StringComparison.OrdinalIgnoreCase) && e.IsSigned == false && inUserWritable) { score += 10; reasons.Add("Starts automatically with Windows."); }

        score = Math.Min(score, 100);
        var level = score >= 70 ? SuspicionLevel.High : score >= 40 ? SuspicionLevel.Medium : score >= 20 ? SuspicionLevel.Low : SuspicionLevel.None;
        return new SuspicionResult(e, score, level, reasons);
    }

    /// <summary>Windows paths are analysed on any OS, so split on both separators ourselves.</summary>
    private static string LastSegment(string path) => path[(path.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];

    internal static bool HasDoubleExtension(string file)
    {
        string[] doc = { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".jpg", ".jpeg", ".png", ".txt", ".mp3", ".mp4", ".zip" };
        string[] exe = { ".exe", ".scr", ".bat", ".cmd", ".com", ".vbs", ".js", ".ps1", ".lnk" };
        var ext = System.IO.Path.GetExtension(file);
        var inner = System.IO.Path.GetExtension(System.IO.Path.GetFileNameWithoutExtension(file));
        return exe.Contains(ext) && doc.Contains(inner);
    }

    /// <summary>Long names with almost no vowels or a mix of digits and letters, e.g. "x8k2qz9wv1".</summary>
    internal static bool LooksRandom(string name)
    {
        if (name.Length < 8) return false;
        var letters = name.Count(char.IsLetter);
        if (letters < 5) return false;
        int vowels = name.Count(c => "aeiou".Contains(c));
        int digits = name.Count(char.IsDigit);
        return (double)vowels / letters < 0.15 || (digits >= 3 && letters >= 3 && name.All(char.IsLetterOrDigit) && name.Length >= 10);
    }
}
