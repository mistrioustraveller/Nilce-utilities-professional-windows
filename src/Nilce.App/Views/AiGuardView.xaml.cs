using System.Windows;
using System.Windows.Controls;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.DeepScan;
using Nilce.Core.Scanning;
using Nilce.Core.Tasks;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public partial class AiGuardView : UserControl
{
    private bool _busy;

    public AiGuardView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) RefreshQuarantine(); };
    }

    private static string Level(Severity s) => s switch
    {
        Severity.Critical => "Critical", Severity.AttentionRequired => "Attention", Severity.OptimizationAvailable => "Can improve", _ => "Not measured",
    };

    private void RefreshQuarantine()
    {
        var items = GuardCollector.QuarantineList();
        Quarantine.ItemsSource = items;
        QuarantineLabel.Text = items.Count == 0 ? "Quarantine: nothing isolated." : $"Quarantine: {items.Count} file(s) isolated. Select one to restore it.";
    }

    /// <summary>Runs the guard scan; also used by the screenshot mode.</summary>
    public async Task ScanAsync()
    {
        if (_busy) return;
        _busy = true; ScanButton.IsEnabled = false;
        Summary.Text = "Scanning for malware and spyware...";
        try
        {
            Nilce.Core.Security.GuardReport? report = null;
            var job = await TaskCenter.Shared.RunAsync("AI Security Guard scan", true, async (note, ct) =>
            {
                note.Report("Reading Defender status, programs, hosts, proxy, tasks and services...");
                var ctx = await AppState.BuildContextAsync();
                bool? rt = ctx.Status?.Defender.IsAvailable == true ? ctx.Status.Defender.Value.RealTimeProtectionEnabled : null;
                var input = await GuardCollector.CollectAsync(rt, ct);
                AppState.Suspicious = input.Programs;
                report = Nilce.Core.Security.GuardEngine.Analyze(input);
                return report.Summary;
            });
            if (report is null) { Summary.Text = job.State == JobState.Cancelled ? "Scan cancelled." : "The scan failed: " + job.Message; return; }
            if (App.ScreenshotMode) foreach (var f in report.Proposals) Console.WriteLine($"GUARD: {f.Severity} | {f.Problem} | {f.Detail}");
            Gauge.Value = report.Score;
            Summary.Text = report.Summary;
            Cards.ItemsSource = report.Proposals.Select(p => new ProposalRow(Level(p.Severity), p.Problem, p.Detail, p.ProposedFix, p.Risk, p)).ToList();
            Status.Text = "Finished. Findings are warning signs with reasons, not proof of infection.";
        }
        catch (Exception ex) { Log.Error("AI Guard", ex); Summary.Text = "The scan failed: " + ex.Message; }
        finally { _busy = false; ScanButton.IsEnabled = true; RefreshQuarantine(); }
    }

    private async void OnScan(object s, RoutedEventArgs e) => await ScanAsync();

    private async void OnFull(object s, RoutedEventArgs e)
    {
        var p = new Proposal("guard.full", "Full Defender scan", "", Severity.Information, ScanCategory.Security, "", FixKind.Defender, "defender:full", false, "Low");
        FullButton.IsEnabled = false; FixResult.Text = "Running a full Microsoft Defender scan (it can take a long time)...";
        try
        {
            var job = await TaskCenter.Shared.RunAsync("Defender full scan", true, async (note, ct) => await FixExecutor.RunAsync(p, ct));
            FixResult.Text = job.State == JobState.Done ? job.Message : "Defender scan: " + job.State + " " + job.Message;
        }
        catch (Exception ex) { Log.Error("Full scan", ex); FixResult.Text = "Failed: " + ex.Message; }
        finally { FullButton.IsEnabled = true; }
    }

    private async void OnFixCard(object s, RoutedEventArgs e)
    {
        if (s is not Button { Tag: ProposalRow row } btn) return;
        btn.IsEnabled = false; FixResult.Text = "Working...";
        try { FixResult.Text = $"{row.Title}: " + await FixExecutor.RunAsync(row.Proposal, CancellationToken.None); }
        catch (Exception ex) { Log.Error("Guard repair", ex); FixResult.Text = "Failed: " + ex.Message; }
        finally { btn.IsEnabled = true; RefreshQuarantine(); }
    }

    private void OnRestore(object s, RoutedEventArgs e)
    {
        if (Quarantine.SelectedItem is not QuarantineItem it) { Ui.Info("Select a quarantined file first."); return; }
        if (!Ui.Confirm($"Restore this file to its original place?\n\n{it.OriginalPath}\n\nOnly do this if you are sure it is safe.")) return;
        FixResult.Text = GuardCollector.Restore(it);
        RefreshQuarantine();
    }
}
