using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.Repair;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public partial class RepairView : UserControl
{
    // Only one repair may run at a time across the whole app, so repairs cannot conflict.
    private static int _running;
    private CancellationTokenSource? _cts;

    public RepairView()
    {
        InitializeComponent();
        OpList.ItemsSource = RepairCatalog.All;
        OpList.SelectedIndex = 0;
        AdminBanner.Visibility = Ui.IsElevated ? Visibility.Collapsed : Visibility.Visible;
    }

    private RepairOperation? Selected => OpList.SelectedItem as RepairOperation;

    private void OnSelect(object s, SelectionChangedEventArgs e)
    {
        if (Selected is not { } op) return;
        OpTitle.Text = op.Title;
        OpDetail.Text =
            $"Problem: {op.Problem}\nSolution: {op.Solution}\nRisk: {op.Risk}\nRequires: {(op.NeedsAdmin ? "administrator rights" : "standard rights")}\n" +
            $"Estimated time: {op.Duration}\nRestart: {(op.MayNeedRestart ? "may be needed" : "not needed")}\nBackup: {op.BackupNote}";
    }

    private void OnElevate(object s, RoutedEventArgs e) => Ui.RestartAsAdministrator();

    private async void OnRun(object s, RoutedEventArgs e)
    {
        if (Selected is not { } op) return;
        if (op.NeedsAdmin && !Ui.IsElevated)
        {
            if (Ui.Confirm("This repair needs administrator rights. Restart NILCE as administrator now?")) Ui.RestartAsAdministrator();
            return;
        }
        string warn = op.Risk == RepairRisk.Medium ? "\n\nThis repair changes system settings. Creating a restore point first is recommended." : "";
        if (!Ui.Confirm($"Run: {op.Title}?\n\n{op.Solution}\nEstimated time: {op.Duration}{warn}")) return;
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) { Ui.Info("Another repair is already running. Wait for it to finish."); return; }

        _cts = new CancellationTokenSource();
        RunButton.IsEnabled = false; CancelButton.IsEnabled = true; OpList.IsEnabled = false; Busy.Visibility = Visibility.Visible;
        Output.Clear(); Verify.Text = "";
        Result.Foreground = (Brush)FindResource("TextPrimary");
        Result.Text = $"Running {op.Title}... (progress is shown below exactly as Windows reports it)";
        try
        {
            var lines = new Progress<string>(l => { Output.AppendText(l + "\n"); Output.ScrollToEnd(); });
            Log.Info($"Repair started: {op.Id}");
            var report = await RepairRunner.RunAsync(op, new ProcessRunner(), lines, _cts.Token);
            Log.Info($"Repair finished: {op.Id} exit={report.Run.ExitCode} verdict={report.Assessment.Verdict} duration={report.Run.Duration}");
            var (color, label) = report.Assessment.Verdict switch
            {
                RepairVerdict.Succeeded => ("Emerald", "Succeeded"),
                RepairVerdict.SucceededWithWarnings => ("Amber", "Finished with warnings"),
                RepairVerdict.NotRun => ("Muted", "Cancelled"),
                _ => ("Crimson", "Failed"),
            };
            Result.Foreground = (Brush)FindResource(color);
            Result.Text = $"{label}: {report.Assessment.Summary}  (exit code {report.Run.ExitCode}, {report.Run.Duration.TotalSeconds:0} s)";
            if (report.Verification is { } v) Verify.Text = $"Verification: {v.Summary}";
            else if (op.Verification is not null && report.Assessment.Verdict is RepairVerdict.Failed or RepairVerdict.NotRun) Verify.Text = "Verification was not run because the repair did not succeed.";
            if (report.Assessment.Verdict is RepairVerdict.Succeeded && op.MayNeedRestart) Verify.Text += (Verify.Text.Length > 0 ? "  " : "") + "A restart is recommended.";
        }
        catch (Exception ex)
        {
            Log.Error("Repair", ex);
            Result.Foreground = (Brush)FindResource("Crimson");
            Result.Text = "Failed: " + ex.Message;
        }
        finally
        {
            _cts.Dispose(); _cts = null;
            RunButton.IsEnabled = true; CancelButton.IsEnabled = false; OpList.IsEnabled = true; Busy.Visibility = Visibility.Collapsed;
            Interlocked.Exchange(ref _running, 0);
        }
    }

    private void OnCancel(object s, RoutedEventArgs e) => _cts?.Cancel();

    private async void OnRestorePoint(object s, RoutedEventArgs e)
    {
        if (!Ui.IsElevated)
        {
            if (Ui.Confirm("Creating a restore point needs administrator rights. Restart NILCE as administrator now?")) Ui.RestartAsAdministrator();
            return;
        }
        if (!Ui.Confirm("Create a System Restore point now? Windows allows only one automatic restore point per 24 hours by default.")) return;
        string? error = await Task.Run(() => RestorePoint.Create("NILCE Professional before repair"));
        if (error is null) { Result.Foreground = (Brush)FindResource("Emerald"); Result.Text = "Restore point created."; }
        else { Result.Foreground = (Brush)FindResource("Crimson"); Result.Text = "Restore point not created: " + error; }
    }
}
