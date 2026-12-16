using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.Processes;
using Nilce.Core.Repair;
using Nilce.Core.Security;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public sealed record SuspicionRow(string LevelText, string Name, string Source, string SignedText, string Why, SuspicionResult Result);

public partial class ThreatCheckView : UserControl
{
    private List<SuspicionRow> _all = new();
    private bool _busy;

    public ThreatCheckView() { InitializeComponent(); }

    private async void OnAnalyze(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true; AnalyzeButton.IsEnabled = false;
        Summary.Text = "Checking digital signatures of running and startup programs... this can take a minute.";
        try
        {
            var results = await Task.Run(() =>
            {
                var items = SignatureVerifier.RunningPrograms().Concat(SignatureVerifier.StartupPrograms()).ToList();
                return items.Select(ThreatHeuristics.Analyze).OrderByDescending(r => r.Score).ToList();
            });
            AppState.Suspicious = results;
            _all = results.Select(r => new SuspicionRow(r.Level == SuspicionLevel.None ? "OK" : r.Level.ToString(), r.Item.Name, r.Item.Source,
                r.Item.IsSigned switch { true => "Signed" + (r.Item.Publisher is null ? "" : $" ({r.Item.Publisher})"), false => "Not signed", _ => "Unknown" },
                r.Reasons.Count == 0 ? "" : string.Join(" ", r.Reasons), r)).ToList();
            Apply();
            int flagged = results.Count(r => r.Level >= SuspicionLevel.Medium);
            Summary.Text = $"Checked {results.Count} programs. {flagged} worth a closer look. Flags are warning signs, not proof of malware: scan them with Microsoft Defender before removing anything.";
        }
        catch (Exception ex) { Log.Error("Threat check", ex); Summary.Text = "Analysis failed: " + ex.Message; }
        finally { _busy = false; AnalyzeButton.IsEnabled = true; }
    }

    private void Apply() => Grid.ItemsSource = OnlyFlagged.IsChecked == true ? _all.Where(r => r.Result.Level != SuspicionLevel.None).ToList() : _all;
    private void OnFilter(object s, RoutedEventArgs e) { if (IsLoaded) Apply(); }

    private SuspicionRow? Selected()
    {
        if (Grid.SelectedItem is SuspicionRow r) return r;
        Ui.Info("Select a program in the list first.");
        return null;
    }

    private async void OnDefenderScan(object s, RoutedEventArgs e)
    {
        if (Selected() is not { } row) return;
        string? mp = DefenderActions.FindMpCmdRun();
        if (mp is null) { Ui.Error("Microsoft Defender's scanner was not found on this computer."); return; }
        Summary.Text = $"Scanning {row.Name} with Microsoft Defender...";
        var run = await new ProcessRunner().RunAbsoluteAsync(mp, $"-Scan -ScanType 3 -File \"{row.Result.Item.Path}\"", TimeSpan.FromMinutes(10), null, CancellationToken.None);
        var a = SecurityAssess.AssessScan(run);
        Log.Info($"Defender file scan {row.Result.Item.Path}: exit={run.ExitCode} {a.Verdict}");
        Summary.Text = $"Defender result for {row.Name}: {a.Summary}";
        if (a.Verdict == RepairVerdict.SucceededWithWarnings && a.Summary.Contains("threat"))
            Ui.Info("Microsoft Defender found a threat. Open Windows Security > Protection history to review it and choose Remove or Quarantine.", "Threat found");
    }

    private async void OnEnd(object s, RoutedEventArgs e)
    {
        if (Selected() is not { } row) return;
        if (row.Result.Item.ProcessId is not int pid) { Ui.Info("This entry is not a running program."); return; }
        if (ProcessRules.IsProtected(row.Name, pid)) { Ui.Info($"{row.Name} is protected and cannot be ended from NILCE."); return; }
        if (!Ui.Confirm($"End {row.Name}?\n\nUnsaved work in it will be lost. This does not remove the file; scan it with Defender first if you suspect malware.")) return;
        var info = new Nilce.Core.Processes.ProcessRow(pid, Path.GetFileNameWithoutExtension(row.Name), 0, 0, null, false);
        string? err = await Task.Run(() => ProcessSampler.End(info));
        Summary.Text = err is null ? $"Ended {row.Name}." : $"Could not end {row.Name}: {err}";
    }

    private async void OnDisableStartup(object s, RoutedEventArgs e)
    {
        if (Selected() is not { } row) return;
        if (!row.Source.StartsWith("Startup: ")) { Ui.Info("Only items from the startup list can be disabled here."); return; }
        string name = row.Source["Startup: ".Length..];
        var entry = StartupManager.List().FirstOrDefault(x => x.Name == name);
        if (entry is null) { Ui.Error("That startup entry no longer exists."); return; }
        if (!Ui.Confirm($"Stop {name} from starting with Windows?\n\nThis can be undone in the Startup Manager.")) return;
        string? err = await Task.Run(() => StartupManager.SetEnabled(entry, false));
        Summary.Text = err is null ? $"{name} will no longer start with Windows (reversible in Startup Manager)." : err;
    }

    private void OnLocate(object s, RoutedEventArgs e)
    {
        if (Selected() is not { } row) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{row.Result.Item.Path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Ui.Error(ex.Message); }
    }
}
