using System.Windows;
using System.Windows.Controls;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.Repair;
using Nilce.Core.Updates;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public partial class UpdatesView : UserControl
{
    private bool _busy;

    public UpdatesView() => InitializeComponent();

    public async Task CheckAsync()
    {
        if (_busy) return;
        _busy = true; Status.Text = "Asking winget... this can take a minute.";
        try
        {
            var (ok, list, note) = await Task.Run(() => WingetUpdates.ListAsync(CancellationToken.None));
            Table.ItemsSource = list;
            Status.Text = note;
            if (!ok) Log.Warn("Software updates: " + note);
        }
        catch (Exception ex) { Log.Error("Updates", ex); Status.Text = "Could not check: " + ex.Message; }
        finally { _busy = false; }
    }

    private async void OnCheck(object s, RoutedEventArgs e) => await CheckAsync();
    private void OnSelect(object s, SelectionChangedEventArgs e) => UpdateButton.IsEnabled = Table.SelectedItem is AppUpdate;

    private async void OnUpdate(object s, RoutedEventArgs e)
    {
        if (_busy || Table.SelectedItem is not AppUpdate u) return;
        if (!Ui.Confirm($"Update {u.Name} from {u.Current} to {u.Available}?\n\nwinget will download it from its official source. The program may need to be closed.")) return;
        _busy = true; UpdateButton.IsEnabled = false; Status.Text = $"Updating {u.Name}...";
        try
        {
            RepairRunResult? r = await Task.Run(() => WingetUpdates.UpdateAsync(u.Id, CancellationToken.None));
            Log.Info($"winget update {u.Id}: exit {r?.ExitCode}");
            Status.Text = r is null ? "winget is not available." : r.ExitCode == 0 ? $"{u.Name} was updated. Check again to confirm." : $"winget reported exit code {r.ExitCode} for {u.Name}. It may need administrator rights or the program to be closed.";
        }
        catch (Exception ex) { Log.Error("Update", ex); Status.Text = "Update failed: " + ex.Message; }
        finally { _busy = false; UpdateButton.IsEnabled = Table.SelectedItem is AppUpdate; }
    }
}
