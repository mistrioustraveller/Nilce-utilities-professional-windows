using System.Windows;
using System.Windows.Controls;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.Repair;
using Nilce.Core.Scanning;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public partial class NetworkView : UserControl
{
    private bool _busy;

    public NetworkView()
    {
        InitializeComponent();
        IsVisibleChanged += async (_, _) => { if (IsVisible) Adapters.ItemsSource = await Task.Run(NetworkDiagnostics.Adapters); };
    }

    private void SetBusy(bool busy, string? text = null)
    {
        _busy = busy;
        Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RunButton.IsEnabled = !busy; FlushButton.IsEnabled = !busy;
        if (text is not null) Summary.Text = text;
    }

    private async void OnRun(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true, "Starting...");
        Findings.ItemsSource = null;
        try
        {
            var progress = new Progress<string>(t => Summary.Text = t + "...");
            var list = await Task.Run(() => NetworkDiagnostics.DiagnoseAsync(progress, CancellationToken.None));
            Findings.ItemsSource = list.OrderByDescending(f => f.Severity == Severity.Unknown ? 0 : (int)f.Severity).ToList();
            int bad = list.Count(f => f.Severity is Severity.Critical or Severity.AttentionRequired);
            SetBusy(false, bad == 0 ? "Diagnostics finished. No network problems were found." : $"Diagnostics finished. {bad} problem(s) need attention.");
            Adapters.ItemsSource = await Task.Run(NetworkDiagnostics.Adapters);
        }
        catch (Exception ex) { Log.Error("Network diagnostics", ex); SetBusy(false, "Diagnostics failed: " + ex.Message); }
    }

    private async void OnFlush(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!Ui.IsElevated)
        {
            if (Ui.Confirm("Flushing the DNS cache needs administrator rights. Restart NILCE as administrator now?")) Ui.RestartAsAdministrator();
            return;
        }
        SetBusy(true, "Flushing DNS cache...");
        var report = await RepairRunner.RunAsync(RepairCatalog.Get("dns-flush"), new ProcessRunner(), null, CancellationToken.None);
        SetBusy(false, $"{report.Assessment.Verdict}: {report.Assessment.Summary}");
    }

    private async void OnSpeed(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!Ui.Confirm("The speed test downloads about 25 MB from Cloudflare's public speed-test server (speed.cloudflare.com). Your IP address will be visible to that server.\n\nRun it?")) return;
        SetBusy(true, "Measuring download speed...");
        double? mbps = await Task.Run(() => NetworkDiagnostics.DownloadSpeedMbpsAsync(CancellationToken.None));
        SetBusy(false, mbps is null ? "The speed test could not complete. Check your internet connection." : $"Download speed: {mbps:0.0} Mbps (single connection, so it can read lower than your plan's maximum). Upload speed is not measured.");
    }
}
