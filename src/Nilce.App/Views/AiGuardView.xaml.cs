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
    private List<ProposalRow> _rows = new();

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
            _rows = report.Proposals.Select(p => new ProposalRow(Level(p.Severity), p.Problem, p.Detail, p.ProposedFix, p.Risk, p)).ToList();
            Cards.ItemsSource = _rows;
            Status.Text = "Finished. Findings are warning signs with reasons, not proof of infection.";
        }
        catch (Exception ex) { Log.Error("AI Guard", ex); Summary.Text = "The scan failed: " + ex.Message; }
        finally { _busy = false; ScanButton.IsEnabled = true; RefreshQuarantine(); }
    }

    private async void OnScan(object s, RoutedEventArgs e) => await ScanAsync();

    private static string[] RiskyFolders()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[]
        {
            Path.Combine(home, "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Path.GetTempPath(),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"C:\Users\Public",
        };
    }

    private async void OnFileScan(object s, RoutedEventArgs e) => await FileScanAsync(RiskyFolders(), null);

    private async void OnFolderScan(object s, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder to scan for threats" };
        if (dlg.ShowDialog() == true) await FileScanAsync(new[] { dlg.FolderName }, null);
    }

    /// <summary>Scans files with a live display of the current file, percent, and files and folders scanned. <paramref name="maxSeconds"/> is only used by the screenshot mode.</summary>
    public async Task FileScanAsync(IEnumerable<string> roots, int? maxSeconds)
    {
        if (_busy) return;
        _busy = true; ScanButton.IsEnabled = false; FileScanButton.IsEnabled = false; FolderScanButton.IsEnabled = false;
        ScanPanel.Visibility = Visibility.Visible; ScanPanel.Reset();
        Summary.Text = "Scanning files...";
        var progress = new Progress<Nilce.Core.Files.FileScanProgress>(ScanPanel.Update);
        try
        {
            Nilce.Core.Files.FileScanOutcome? outcome = null;
            var job = await TaskCenter.Shared.RunAsync("AI Security Guard file scan", true, async (note, ct) =>
            {
                using var limit = maxSeconds is null ? new CancellationTokenSource() : new CancellationTokenSource(TimeSpan.FromSeconds(maxSeconds.Value));
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
                var rootList = roots.ToList();
                note.Report("Scanning " + string.Join("; ", rootList.Take(3)));
                try { outcome = await Task.Run(() => Nilce.Core.Files.FileThreatScan.Run(rootList, SignatureVerifier.Check, progress, linked.Token), linked.Token); }
                catch (OperationCanceledException) when (limit.IsCancellationRequested && !ct.IsCancellationRequested) { return "Stopped at the time limit"; }
                return outcome is null ? "No result" : $"{outcome.FilesScanned:N0} files, {outcome.DirectoriesScanned:N0} folders, {outcome.Flagged.Count} flagged";
            });
            if (outcome is null) { Summary.Text = job.State == JobState.Cancelled ? "File scan cancelled." : "File scan stopped early. Partial counts are shown above."; return; }
            var proposals = Nilce.Core.Security.GuardEngine.ProgramProposals(outcome.Flagged);
            if (App.ScreenshotMode) foreach (var f in proposals) Console.WriteLine($"GUARD-FILE: {f.Severity} | {f.Problem}");
            var extra = proposals.Select(p => new ProposalRow(Level(p.Severity), p.Problem, p.Detail, p.ProposedFix, p.Risk, p)).ToList();
            _rows = extra.Concat(_rows.Where(r => !r.Proposal.CheckId.StartsWith("guard.program") && !r.Proposal.CheckId.StartsWith("guard.stalkerware"))).ToList();
            Cards.ItemsSource = _rows;
            Summary.Text = $"Scanned {outcome.FilesScanned:N0} files in {outcome.DirectoriesScanned:N0} folders. {outcome.Analysed:N0} programs and scripts were checked in depth; {proposals.Count} worth a look. Flags are warning signs, not proof; Defender gives the verdict.";
            Status.Text = "File scan finished.";
        }
        catch (Exception ex) { Log.Error("Guard file scan", ex); Summary.Text = "The file scan failed: " + ex.Message; }
        finally { _busy = false; ScanButton.IsEnabled = true; FileScanButton.IsEnabled = true; FolderScanButton.IsEnabled = true; }
    }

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
