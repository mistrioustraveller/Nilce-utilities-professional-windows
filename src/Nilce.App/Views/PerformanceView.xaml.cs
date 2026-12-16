using System.Windows;
using System.Windows.Controls;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public sealed record PlanRow(string Name, string Profile, string ActiveText, PowerPlan Plan);

public partial class PerformanceView : UserControl
{
    private Guid? _previous;
    private bool _busy;

    public PerformanceView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) LoadPlans(); };
    }

    private void LoadPlans()
    {
        var plans = PowerPlans.List();
        Plans.ItemsSource = plans.Select(p => new PlanRow(p.Name,
            p.Id == PowerPlans.HighPerformance ? "Maximum performance" : p.Id == PowerPlans.Balanced ? "Balanced" : p.Id == PowerPlans.PowerSaver ? "Battery saver" : "Custom",
            p.Active ? "Active" : "", p)).ToList();
    }

    private void SetBusy(bool busy, string? text = null)
    {
        _busy = busy; Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        MeasureButton.IsEnabled = SwitchButton.IsEnabled = !busy;
        if (text is not null) Results.Text = text;
    }

    private static Task<double> Measure() => Task.Run(() => PowerPlans.MeasureCpuThroughputMBps(TimeSpan.FromSeconds(3)));

    private async void OnMeasure(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true, "Measuring (3 seconds)...");
        double v = await Measure();
        SetBusy(false, $"CPU workload throughput: {v:0} MB/s with the current power plan.\nClose other programs for a steadier number. Results vary a few percent between runs.");
    }

    private async void OnSwitch(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        if (Plans.SelectedItem is not PlanRow row) { Ui.Info("Select a power plan first."); return; }
        if (row.Plan.Active) { Ui.Info("That plan is already active."); return; }
        if (!Ui.Confirm($"Switch Windows to the \"{row.Name}\" power plan?\n\nNILCE measures before and after, and you can restore the previous plan with one click.")) return;
        SetBusy(true, "Measuring the current plan (3 seconds)...");
        double before = await Measure();
        _previous = PowerPlans.Active();
        string? err = await Task.Run(() => PowerPlans.Activate(row.Plan.Id));
        if (err is not null) { SetBusy(false, "Not changed: " + err); return; }
        Results.Text = "Plan switched. Measuring again (3 seconds)...";
        await Task.Delay(1500);
        double after = await Measure();
        double pct = before > 0 ? (after - before) / before * 100 : 0;
        Log.Info($"Power plan switched to {row.Name}: {before:0} -> {after:0} MB/s ({pct:+0.0;-0.0}%)");
        SetBusy(false, $"Before: {before:0} MB/s\nAfter ({row.Name}): {after:0} MB/s\nChange: {pct:+0.0;-0.0}%\n\n" +
            (Math.Abs(pct) < 3 ? "No meaningful difference was measured. On many computers this plan does not change raw CPU speed; it changes how fast the CPU ramps up, heat and battery life." :
             pct > 0 ? "Measured improvement for this CPU workload." : "This plan measured slower for this workload, which is expected for a power-saving plan."));
        RestoreButton.IsEnabled = _previous is not null;
        LoadPlans();
    }

    private void OnRestore(object s, RoutedEventArgs e)
    {
        if (_previous is not Guid id) return;
        string? err = PowerPlans.Activate(id);
        Results.Text = err is null ? "Previous power plan restored." : "Could not restore: " + err;
        if (err is null) RestoreButton.IsEnabled = false;
        LoadPlans();
    }
}
