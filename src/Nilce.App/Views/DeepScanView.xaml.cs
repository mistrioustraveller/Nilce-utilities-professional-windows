using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.DeepScan;
using Nilce.Core.Scanning;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public sealed record ProposalRow(string Level, string Problem, string Fix, string Risk, Proposal Proposal);

public partial class DeepScanView : UserControl
{
    private CancellationTokenSource? _cts;
    private string? _reportPath;

    public DeepScanView()
    {
        InitializeComponent();
        AdminButton.Visibility = Ui.IsElevated ? Visibility.Collapsed : Visibility.Visible;
        Grid.SelectionChanged += (_, _) => FixButton.IsEnabled = Grid.SelectedItem is ProposalRow;
        AppState.ActionRequested += id => { if (id == "deepscan") Dispatcher.Invoke(() => OnStart(this, new RoutedEventArgs())); };
    }

    private void OnAdmin(object s, RoutedEventArgs e) => Ui.RestartAsAdministrator();
    private void OnCancel(object s, RoutedEventArgs e) => _cts?.Cancel();

    public async Task RunScanAsync(DeepScanOptions options)
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        StartButton.IsEnabled = false; CancelButton.IsEnabled = true; FixResult.Text = ""; Grid.ItemsSource = null;
        var progress = new Progress<ScanProgress>(p => { Bar.Value = p.Percent; Status.Text = $"{p.CurrentOperation}  ({p.CompletedChecks}/{p.TotalChecks}, {p.Elapsed:mm\\:ss})"; });
        try
        {
            var result = await Task.Run(() => DeepScanRunner.RunAsync(AppState.Probe, options, progress, _cts.Token));
            AppState.LastScan = result.Scan;
            _reportPath = DeepScanReport.Save(result, AppPaths.Reports);
            Log.Info($"Deep scan finished: {result.Proposals.Count} proposals, report {_reportPath}");
            Grid.ItemsSource = result.Proposals.Select(p => new ProposalRow(p.Severity switch
            {
                Severity.Critical => "Critical", Severity.AttentionRequired => "Attention", Severity.OptimizationAvailable => "Can improve", _ => "Not measured",
            }, p.Problem + (string.IsNullOrWhiteSpace(p.Detail) ? "" : " - " + p.Detail), p.ProposedFix, p.Risk, p)).ToList();
            Bar.Value = 100;
            Status.Text = result.Scan.WasCancelled ? "Scan cancelled; partial results shown." :
                $"Finished in {result.Scan.Duration.TotalMinutes:0.0} min: {result.Proposals.Count} problem(s) with a proposed repair. Report saved: {_reportPath}" +
                (result.NotRun.Count > 0 ? $"  Not run: {string.Join("; ", result.NotRun)}" : "");
        }
        catch (Exception ex) { Log.Error("Deep scan", ex); Status.Text = "Deep scan failed: " + ex.Message; }
        finally { _cts.Dispose(); _cts = null; StartButton.IsEnabled = true; CancelButton.IsEnabled = false; }
    }

    private async void OnStart(object s, RoutedEventArgs e) => await RunScanAsync(new DeepScanOptions());

    private async void OnFix(object s, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not ProposalRow row) return;
        FixButton.IsEnabled = false; FixResult.Text = "Working...";
        try { FixResult.Text = await FixExecutor.RunAsync(row.Proposal, CancellationToken.None); }
        catch (Exception ex) { Log.Error("Apply repair", ex); FixResult.Text = "Failed: " + ex.Message; }
        finally { FixButton.IsEnabled = Grid.SelectedItem is ProposalRow; }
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
