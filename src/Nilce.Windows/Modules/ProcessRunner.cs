using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using Nilce.Core.Repair;

namespace Nilce.Windows.Modules;

/// <summary>Runs allowlisted Windows tools silently (no console window) and captures their real output and exit code.</summary>
[SupportedOSPlatform("windows")]
public sealed class ProcessRunner : IProcessRunner
{
    static ProcessRunner() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static bool IsElevated()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public Task<RepairRunResult> RunAsync(string fileName, string arguments, TimeSpan timeout, IProgress<string>? output, CancellationToken ct)
        => RunCoreAsync(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), fileName), fileName, arguments, timeout, output, ct);

    /// <summary>For a specific installed tool such as Microsoft Defender's MpCmdRun.exe. The caller must pass a full path found on this computer.</summary>
    public Task<RepairRunResult> RunAbsoluteAsync(string fullPath, string arguments, TimeSpan timeout, IProgress<string>? output, CancellationToken ct)
        => RunCoreAsync(fullPath, Path.GetFileName(fullPath), arguments, timeout, output, ct);

    private async Task<RepairRunResult> RunCoreAsync(string fullPath, string fileName, string arguments, TimeSpan timeout, IProgress<string>? output, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        // sfc.exe writes UTF-16; most other tools write in the OEM code page.
        Encoding enc = fileName.Equals("sfc.exe", StringComparison.OrdinalIgnoreCase)
            ? Encoding.Unicode
            : Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var psi = new ProcessStartInfo(fullPath, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = enc,
            StandardErrorEncoding = enc,
            WorkingDirectory = system,
        };
        var sb = new StringBuilder();
        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        void OnData(object _, DataReceivedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            var line = e.Data.Replace("\0", "").TrimEnd();
            if (line.Length == 0) return;
            lock (sb) sb.AppendLine(line);
            output?.Report(line);
        }
        proc.OutputDataReceived += OnData;
        proc.ErrorDataReceived += OnData;
        try { proc.Start(); }
        catch (Exception ex)
        {
            return new RepairRunResult(-1, $"Could not start {fileName}: {ex.Message}", sw.Elapsed, false, false);
        }
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        bool timedOut = false, cancelled = false;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try { await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            cancelled = ct.IsCancellationRequested;
            timedOut = !cancelled;
            try { proc.Kill(entireProcessTree: true); } catch { }
        }
        if (!timedOut && !cancelled) proc.WaitForExit(); // flush async output
        string text; lock (sb) text = sb.ToString();
        return new RepairRunResult(proc.HasExited ? proc.ExitCode : -1, text, sw.Elapsed, timedOut, cancelled);
    }
}
