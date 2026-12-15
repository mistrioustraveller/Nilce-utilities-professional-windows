using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.Health;
using Nilce.Core.Repair;
using Nilce.Core.Scanning;
using Nilce.Core.Security;
using Nilce.Windows;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public sealed record ThreatView(string When, string Name, string ActiveText, string Resources);

public partial class SecurityView : UserControl
{
    private CancellationTokenSource? _cts;
    private int _busy;

    public SecurityView()
    {
        InitializeComponent();
        IsVisibleChanged += async (_, _) => { if (IsVisible) await RefreshAsync(); };
    }

    private async Task RefreshAsync()
    {
        using var probe = new WindowsSystemProbe();
        var status = await probe.ReadStatusAsync(CancellationToken.None);
        var list = new List<Finding>();
        if (status.Defender.IsAvailable) list.AddRange(Evaluators.Defender(status.Defender.Value));
        else list.Add(new Finding("security.defender", ScanCategory.Security, Severity.Unknown, "Microsoft Defender status unavailable", status.Defender.UnavailableReason ?? "Another antivirus may be managing protection.", "Open Windows Security to see which product protects this PC."));
        if (status.Firewall.IsAvailable) list.Add(Evaluators.Firewall(status.Firewall.Value));
        if (status.Defender.IsAvailable && status.Defender.Value.LastQuickScan is DateTime q)
            list.Add(new Finding("security.lastscan", ScanCategory.Security, (DateTime.Now - q).TotalDays > 14 ? Severity.OptimizationAvailable : Severity.Healthy, "Last quick scan", q.ToString("g") + (( DateTime.Now - q).TotalDays > 14 ? " (more than 2 weeks ago)." : "."), (DateTime.Now - q).TotalDays > 14 ? "Run a quick scan." : null));
        Findings.ItemsSource = list.OrderByDescending(f => f.Severity == Severity.Unknown ? 0 : (int)f.Severity).ToList();
        var threats = await Task.Run(DefenderActions.ThreatHistory);
        Threats.ItemsSource = threats.Select(t => new ThreatView(t.DetectedAt?.ToString("g") ?? "", t.Name, t.Active ? "Yes" : "No", t.Resources)).ToList();
    }

    private void SetBusy(bool busy)
    {
        Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        UpdateButton.IsEnabled = QuickButton.IsEnabled = FullButton.IsEnabled = RefreshButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
    }

    private async Task RunMp(string title, string args, Func<RepairRunResult, RepairAssessment> assess, TimeSpan timeout)
    {
        string? exe = DefenderActions.FindMpCmdRun();
        if (exe is null) { Ui.Error("Microsoft Defender's command-line tool was not found. Defender may not be installed or another antivirus replaced it."); return; }
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
        _cts = new CancellationTokenSource();
        SetBusy(true);
        Result.Foreground = (Brush)FindResource("TextPrimary");
        Result.Text = $"{title} running...";
        try
        {
            Log.Info($"Defender action started: {title}");
            var run = await new ProcessRunner().RunAbsoluteAsync(exe, args, timeout, null, _cts.Token);
            var a = assess(run);
            Log.Info($"Defender action finished: {title} exit={run.ExitCode} verdict={a.Verdict}");
            var (color, label) = a.Verdict switch { RepairVerdict.Succeeded => ("Emerald", "Done"), RepairVerdict.SucceededWithWarnings => ("Amber", "Finished with notes"), RepairVerdict.NotRun => ("Muted", "Cancelled"), _ => ("Crimson", "Failed") };
            Result.Foreground = (Brush)FindResource(color);
            Result.Text = $"{label}: {a.Summary}  (exit code {run.ExitCode}, {run.Duration.TotalSeconds:0} s)";
        }
        catch (Exception ex) { Log.Error("Defender action", ex); Result.Text = "Failed: " + ex.Message; }
        finally { _cts.Dispose(); _cts = null; SetBusy(false); Interlocked.Exchange(ref _busy, 0); await RefreshAsync(); }
    }

    private async void OnRefresh(object s, RoutedEventArgs e) => await RefreshAsync();
    private async void OnUpdate(object s, RoutedEventArgs e) => await RunMp("Definition update", "-SignatureUpdate", SecurityAssess.AssessSignatureUpdate, TimeSpan.FromMinutes(10));
    private async void OnQuick(object s, RoutedEventArgs e) => await RunMp("Quick scan", "-Scan -ScanType 1", SecurityAssess.AssessScan, TimeSpan.FromHours(1));
    private async void OnFull(object s, RoutedEventArgs e)
    {
        if (!Ui.Confirm("A full scan checks every file and can take an hour or more. Your computer stays usable but may feel slower. Start it?")) return;
        await RunMp("Full scan", "-Scan -ScanType 2", SecurityAssess.AssessScan, TimeSpan.FromHours(6));
    }
    private void OnCancel(object s, RoutedEventArgs e) => _cts?.Cancel();
    private void OnOpenWs(object s, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("windowsdefender:") { UseShellExecute = true }); }
        catch (Exception ex) { Ui.Error("Could not open Windows Security: " + ex.Message); }
    }
}
