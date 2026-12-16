using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.DeepScan;
using Nilce.Core.Scanning;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public sealed record ProposalRow(string Level, string Title, string Detail, string Fix, string Risk, Proposal Proposal)
{
    public string ActionLabel => Proposal.Kind switch
    {
        FixKind.Navigate => "Open",
        FixKind.Manual => "Show steps",
        FixKind.Cleanup => "Clean now",
        FixKind.Optimize => "Optimize",
        FixKind.Defender => "Run with Defender",
        FixKind.Quarantine => "Quarantine",
        FixKind.ResetProxy => "Turn proxy off",
        FixKind.CleanHosts => "Clean hosts file",
        _ => "Apply repair",
    };
}

public partial class DeepScanView : UserControl
{
    private CancellationTokenSource? _cts;
    private string? _reportPath;

    public DeepScanView()
    {
        InitializeComponent();
        AdminButton.Visibility = Ui.IsElevated ? Visibility.Collapsed : Visibility.Visible;
        AppState.ActionRequested += id => { if (id == "deepscan") Dispatcher.Invoke(() => OnStart(this, new RoutedEventArgs())); };
    }

    private void OnAdmin(object s, RoutedEventArgs e) => Ui.RestartAsAdministrator();
    private void OnCancel(object s, RoutedEventArgs e) => _cts?.Cancel();

    public async Task RunScanAsync(DeepScanOptions options)
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        StartButton.IsEnabled = false; CancelButton.IsEnabled = true; FixResult.Text = ""; Grid.ItemsSource = null; Headline.Visibility = Visibility.Collapsed; Empty.Visibility = Visibility.Collapsed;
        IProgress<string>? jobNote = null;
        var progress = new Progress<ScanProgress>(p => { jobNote?.Report($"{p.Percent:0}% - {p.CurrentOperation}"); Bar.Value = p.Percent; Status.Text = $"{p.CurrentOperation}  ({p.CompletedChecks}/{p.TotalChecks}, {p.Elapsed:mm\\:ss})"; });
        try
        {
            var job = await Nilce.Core.Tasks.TaskCenter.Shared.RunAsync("Deep Scan", true, async (note, jct) =>
            {
            jobNote = note;
            using var reg = jct.Register(() => _cts?.Cancel());
            var result = await Task.Run(() => DeepScanRunner.RunAsync(AppState.Probe, options, progress, _cts.Token));
            AppState.LastScan = result.Scan;
            _reportPath = DeepScanReport.Save(result, AppPaths.Reports);
            Log.Info($"Deep scan finished: {result.Proposals.Count} proposals, report {_reportPath}");
            Grid.ItemsSource = result.Proposals.Select(p => new ProposalRow(p.Severity switch
            {
                Severity.Critical => "Critical", Severity.AttentionRequired => "Attention", Severity.OptimizationAvailable => "Can improve", _ => "Not measured",
            }, p.Problem, p.Detail, p.ProposedFix, p.Risk, p)).ToList();
            Bar.Value = 100;
            int crit = result.Proposals.Count(x => x.Severity == Severity.Critical), att = result.Proposals.Count(x => x.Severity == Severity.AttentionRequired);
            Empty.Visibility = Visibility.Collapsed;
            Headline.Visibility = Visibility.Visible;
            Headline.Text = result.Proposals.Count == 0 ? "No problems found. Your PC looks healthy."
                : $"{result.Proposals.Count} problem(s) found: {crit} critical, {att} need attention. Use the button on each card to apply its repair.";
            Headline.SetResourceReference(TextBlock.ForegroundProperty, crit > 0 ? "Crimson" : result.Proposals.Count > 0 ? "Amber" : "Emerald");
            Status.Text = result.Scan.WasCancelled ? "Scan cancelled; partial results shown." :
                $"Finished in {result.Scan.Duration.TotalMinutes:0.0} min: {result.Proposals.Count} problem(s) with a proposed repair. Report saved: {_reportPath}" +
                (result.NotRun.Count > 0 ? $"  Not run: {string.Join("; ", result.NotRun)}" : "");
            return Status.Text;
            });
            if (job.State == Nilce.Core.Tasks.JobState.Failed) Status.Text = "Deep scan failed: " + job.Message;
        }
        catch (Exception ex) { Log.Error("Deep scan", ex); Status.Text = "Deep scan failed: " + ex.Message; }
        finally { _cts.Dispose(); _cts = null; StartButton.IsEnabled = true; CancelButton.IsEnabled = false; }
    }

    private async void OnStart(object s, RoutedEventArgs e) => await RunScanAsync(new DeepScanOptions());

    private async void OnFixCard(object s, RoutedEventArgs e)
    {
        if (s is not Button { Tag: ProposalRow row } btn) return;
        btn.IsEnabled = false; FixResult.Text = "Working...";
        try { FixResult.Text = $"{row.Title}: " + await FixExecutor.RunAsync(row.Proposal, CancellationToken.None); }
        catch (Exception ex) { Log.Error("Apply repair", ex); FixResult.Text = "Failed: " + ex.Message; }
        finally { btn.IsEnabled = true; }
    }

    private void OnOpenReport(object s, RoutedEventArgs e)
    {
        if (_reportPath is null || !File.Exists(_reportPath)) { Ui.Info("Run a Deep Scan first; the report is saved automatically."); return; }
        Process.Start(new ProcessStartInfo(_reportPath) { UseShellExecute = true });
    }

    private void OnOpenFolder(object s, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.Reports);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.Reports}\"") { UseShellExecute = true });
    }
}
