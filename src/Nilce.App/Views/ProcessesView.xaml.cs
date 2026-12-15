using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Nilce.App.Infrastructure;
using Nilce.Core.Processes;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public sealed record ProcessItem(int Id, string Name, string? Description, double Cpu, double MemoryMb, string ProtectedText, ProcessRow Row);

public partial class ProcessesView : UserControl
{
    private readonly ProcessSampler _sampler = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private List<ProcessItem> _all = new();

    public ProcessesView()
    {
        InitializeComponent();
        _timer.Tick += async (_, _) => await RefreshAsync();
        IsVisibleChanged += async (_, e) =>
        {
            if (IsVisible) { await RefreshAsync(); _timer.Start(); } else _timer.Stop();
        };
    }

    private async Task RefreshAsync()
    {
        int? selected = (Grid.SelectedItem as ProcessItem)?.Id;
        var rows = await Task.Run(() => _sampler.Sample());
        _all = rows.OrderByDescending(r => r.WorkingSetBytes)
            .Select(r => new ProcessItem(r.Id, r.Name, r.Description, r.CpuPercent, r.WorkingSetBytes / 1048576.0, r.IsProtected ? "Yes" : "", r)).ToList();
        ApplyFilter();
        if (selected is int id) Grid.SelectedItem = ((IEnumerable<ProcessItem>)Grid.ItemsSource).FirstOrDefault(p => p.Id == id);
        Summary.Text = $"{_all.Count} processes, {_all.Sum(p => p.MemoryMb) / 1024:0.0} GB in use";
    }

    private void ApplyFilter()
    {
        string q = Search.Text.Trim();
        Grid.ItemsSource = q.Length == 0 ? _all : _all.Where(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || (p.Description?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
    }

    private void OnFilter(object sender, TextChangedEventArgs e) => ApplyFilter();

    private async void OnEnd(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not ProcessItem item) { Ui.Info("Select a process first."); return; }
        if (item.Row.IsProtected) { Ui.Info($"{item.Name} is protected. Windows or your security software depends on it, so NILCE will not end it."); return; }
        if (!Ui.Confirm($"End {item.Name} (PID {item.Id})?\n\nUnsaved work in that program will be lost.")) return;
        string? error = await Task.Run(() => ProcessSampler.End(item.Row));
        if (error is not null) Ui.Error($"Could not end {item.Name}: {error}");
        await RefreshAsync();
    }
}
