namespace Nilce.Core;

/// <summary>Minimal thread-safe file log in %LOCALAPPDATA%\NILCE\Logs, one file per day.</summary>
public static class Log
{
    private static readonly object Gate = new();

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex is null ? message : $"{message}{Environment.NewLine}{ex}");

    public static string CurrentFile => Path.Combine(AppPaths.Logs, $"nilce-{DateTime.Now:yyyyMMdd}.log");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
                File.AppendAllText(CurrentFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never crash the app.
        }
    }
}
