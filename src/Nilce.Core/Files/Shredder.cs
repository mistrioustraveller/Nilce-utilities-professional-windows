using System.Security.Cryptography;

namespace Nilce.Core.Files;

public sealed record ShredResult(bool Success, string Message);

/// <summary>Overwrites a file with random data, renames it and deletes it. On SSDs and cloud-synced folders an overwrite
/// cannot be guaranteed to reach every physical copy, and the result message says so.</summary>
public static class Shredder
{
    public static ShredResult Shred(string path, int passes = 3)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return new ShredResult(false, "The file does not exist.");
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0) return new ShredResult(false, "Links are not shredded.");
            info.Attributes = FileAttributes.Normal;
            long length = info.Length;
            var buffer = new byte[81920];
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                for (int p = 0; p < Math.Clamp(passes, 1, 7); p++)
                {
                    fs.Position = 0;
                    long left = length;
                    while (left > 0)
                    {
                        RandomNumberGenerator.Fill(buffer);
                        int n = (int)Math.Min(buffer.Length, left);
                        fs.Write(buffer, 0, n);
                        left -= n;
                    }
                    fs.Flush(true);
                }
            }
            string renamed = Path.Combine(info.DirectoryName!, Guid.NewGuid().ToString("N"));
            File.Move(path, renamed);
            File.Delete(renamed);
            return new ShredResult(true, $"Overwrote {length:N0} bytes {passes} times and deleted the file. On an SSD or a cloud-synced folder, old copies may still exist; full-disk encryption is the reliable protection.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ShredResult(false, ex.Message);
        }
    }
}
