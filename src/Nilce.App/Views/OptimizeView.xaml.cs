using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.Optimize;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public partial class OptimizeView : UserControl
{
    private readonly ObservableCollection<OptimizeStep> _steps = new();
    private Func<string?>? _undo;
    private bool _busy;

    public OptimizeView()
    {
        InitializeComponent();
        Grid.ItemsSource = _steps;
        AdminButton.Visibility = Ui.IsElevated ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnAdmin(object s, RoutedEventArgs e) => Ui.RestartAsAdministrator();

    private void Add(OptimizeStep st) { _steps.Add(st); Log.Info($"Optimize {st.Area}: {st.Action} | {st.Before} -> {st.After} | {st.Result}"); if (st.Undo is not null) { _undo = st.Undo; UndoButton.IsEnabled = true; } }

    private async Task Guard(string label, Func<Task> body)
    {
        if (_busy) return;
        _busy = true; Status.Text = label + " ... (see Task Center if it waits for another heavy task)";
        foreach (var b in new[] { AllButton, CpuButton, RamButton, DiskButton, SysButton }) b.IsEnabled = false;
        try
        {
            var job = await Nilce.Core.Tasks.TaskCenter.Shared.RunAsync("Optimize: " + label, true, async (note, ct) => { note.Report(label); await body(); return "Finished"; });
            Status.Text = job.State == Nilce.Core.Tasks.JobState.Done ? "Done. Compare the Before and After columns below."
                : job.State == Nilce.Core.Tasks.JobState.Cancelled ? "Cancelled." : "Failed: " + job.Message;
        }
        catch (Exception ex) { Log.Error("Optimize", ex); Status.Text = "Failed: " + ex.Message; }
        finally { foreach (var b in new[] { AllButton, CpuButton, RamButton, DiskButton, SysButton }) b.IsEnabled = true; _busy = false; }
    }

    private Task Cpu() => Task.Run(async () => { var st = await Optimizer.OptimizeCpuAsync(CancellationToken.None); Dispatcher.Invoke(() => Add(st)); });
    private Task Ram() => Task.Run(async () => { var st = await Optimizer.OptimizeRamAsync(CancellationToken.None); Dispatcher.Invoke(() => Add(st)); });
    private Task Disk() => Task.Run(async () => { foreach (var st in await Optimizer.OptimizeDisksAsync(new Progress<string>(m => Dispatcher.Invoke(() => Status.Text = m)), CancellationToken.None)) Dispatcher.Invoke(() => Add(st)); });
    private Task Sys() => Task.Run(async () => { foreach (var st in await Optimizer.OptimizeSystemAsync(CancellationToken.None)) Dispatcher.Invoke(() => Add(st)); });

    private async void OnCpu(object s, RoutedEventArgs e) => await Guard("Optimising the processor (two 3-second measurements)", Cpu);
    private async void OnRam(object s, RoutedEventArgs e) => await Guard("Optimising memory", Ram);
    private async void OnDisk(object s, RoutedEventArgs e)
    {
        if (!Ui.IsElevated) { if (Ui.Confirm("Disk optimisation needs administrator rights. Restart NILCE as administrator now?")) Ui.RestartAsAdministrator(); return; }
        await Guard("Optimising disks (can take several minutes)", Disk);
    }
    private async void OnSys(object s, RoutedEventArgs e)
    {
        if (!Ui.Confirm("Create a restore point, remove safe junk files (temp files and browser caches) and refresh the DNS cache?")) return;
        await Guard("Optimising the system", Sys);
    }
    private async void OnAll(object s, RoutedEventArgs e)
    {
        if (!Ui.Confirm("Optimise processor, memory, disks and system now?\n\nA restore point is created first if possible, safe junk is removed, and the processor change can be undone.")) return;
        await Guard("Optimising everything (a few minutes)", async () =>
        {
            await Sys(); await Ram(); await Cpu();
            if (Ui.IsElevated) await Disk(); else Add(new OptimizeStep("Disks", "Windows storage optimiser", "-", "-", "Not run: needs administrator rights. Use Restart as administrator.", false));
        });
    }
    /// <summary>Used by the screenshot mode: runs the same actions as "Optimize everything" without the confirmation dialog.</summary>
    public Task RunAllNoPromptAsync() => Guard("Optimising everything", async () =>
    {
        await Sys(); await Ram(); await Cpu();
        if (Ui.IsElevated) await Disk();
    });

    private void OnUndo(object s, RoutedEventArgs e)
    {
        string? err = _undo?.Invoke();
        Status.Text = err is null ? "Processor change undone." : "Could not undo: " + err;
        if (err is null) { UndoButton.IsEnabled = false; _undo = null; }
    }
}
