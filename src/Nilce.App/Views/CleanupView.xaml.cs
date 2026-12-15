using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.Cleanup;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public sealed class CleanupItemView : INotifyPropertyChanged
{
    public CleanupItemView(CleanupScanResult scan)
    {
        Scan = scan;
        Selected = scan.Location.Risk == CleanupRisk.Safe && scan.TotalBytes > 0;
    }
    public CleanupScanResult Scan { get; }
    private bool _selected;
    public bool Selected { get => _selected; set { _selected = value; PropertyChanged?.Invoke(this, new(nameof(Selected))); } }
    public string Title => Scan.Location.Title;
    public string SizeText => Ui.Size(Scan.TotalBytes);
    public int Files => Scan.Items.Count;
    public string RiskText => Scan.Location.Risk == CleanupRisk.Safe ? "Safe" : "Review";
    public string Explanation => $"{Scan.Location.Explanation}  [{Scan.Location.Root}]";
    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class CleanupView : UserControl
{
    private List<CleanupItemView> _items = new();
    private bool _busy;

    public CleanupView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) RefreshBin(); };
    }

    private void RefreshBin()
    {
        var q = CleanupLocations.QueryRecycleBin();
        BinText.Text = q is null ? "Recycle Bin: size unavailable" : $"Recycle Bin: {q.Value.Items:N0} items, {Ui.Size(q.Value.Bytes)}";
    }

    private async void OnScan(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true; ScanButton.IsEnabled = false; CleanButton.IsEnabled = false;
        Summary.Text = "Scanning... this can take a minute.";
        try
        {
            var scans = await Task.Run(() => CleanupLocations.All().Select(l => CleanupEngine.Scan(l, CancellationToken.None)).Where(r => r.Items.Count > 0).ToList());
            _items = scans.OrderByDescending(r => r.TotalBytes).Select(r => new CleanupItemView(r)).ToList();
            Grid.ItemsSource = _items;
            long total = _items.Sum(i => i.Scan.TotalBytes);
            Summary.Text = _items.Count == 0 ? "Nothing to clean right now." : $"Found {Ui.Size(total)} that can be removed. Review the checked items, then press Clean selected. Items marked Review are not selected by default.";
            CleanButton.IsEnabled = _items.Count > 0;
            if (!Ui.IsElevated) Summary.Text += " Some Windows folders need administrator rights and may be missing from this list.";
        }
        catch (Exception ex) { Log.Error("Cleanup scan", ex); Ui.Error(ex.Message); }
        finally { _busy = false; ScanButton.IsEnabled = true; }
    }

    private async void OnClean(object s, RoutedEventArgs e)
    {
        Grid.CommitEdit(DataGridEditingUnit.Row, true);
        var chosen = _items.Where(i => i.Selected).ToList();
        if (chosen.Count == 0) { Ui.Info("Tick at least one category."); return; }
        long bytes = chosen.Sum(c => c.Scan.TotalBytes);
        string list = string.Join("\n", chosen.Select(c => $"  - {c.Title}: {c.SizeText}, {c.Files:N0} files"));
        if (!Ui.Confirm($"Permanently delete these files ({Ui.Size(bytes)})?\n\n{list}\n\nFiles that are in use are skipped. Personal documents, passwords, cookies and browser history are never touched. Deleted files do not go to the Recycle Bin.")) return;
        _busy = true; CleanButton.IsEnabled = false; ScanButton.IsEnabled = false;
        Summary.Text = "Cleaning...";
        try
        {
            var outcomes = await Task.Run(() => chosen.Select(c => CleanupEngine.Delete(c.Scan, CancellationToken.None)).ToList());
            long freed = outcomes.Sum(o => o.BytesFreed);
            int del = outcomes.Sum(o => o.Deleted), skip = outcomes.Sum(o => o.Skipped);
            Log.Info($"Cleanup: deleted {del} files, skipped {skip}, freed {freed} bytes");
            Summary.Text = $"Done. Removed {del:N0} files and freed {Ui.Size(freed)} (measured). {skip:N0} files were in use or protected and were left alone.";
            _items = new(); Grid.ItemsSource = null;
        }
        catch (Exception ex) { Log.Error("Cleanup", ex); Ui.Error(ex.Message); }
        finally { _busy = false; ScanButton.IsEnabled = true; RefreshBin(); }
    }

    private async void OnEmptyBin(object s, RoutedEventArgs e)
    {
        var q = CleanupLocations.QueryRecycleBin();
        if (q is { Items: 0 }) { Ui.Info("The Recycle Bin is already empty."); return; }
        if (!Ui.Confirm($"Permanently delete everything in the Recycle Bin{(q is null ? "" : $" ({q.Value.Items:N0} items, {Ui.Size(q.Value.Bytes)})")}?\n\nThis cannot be undone.")) return;
        int hr = await Task.Run(CleanupLocations.EmptyRecycleBin);
        var after = CleanupLocations.QueryRecycleBin();
        if (hr != 0 && hr != unchecked((int)0x8000FFFF) && (after is null || after.Value.Items > 0)) Ui.Error($"Windows could not empty the Recycle Bin (code 0x{hr:X}).");
        RefreshBin();
    }
}
