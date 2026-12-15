using System.Windows;
using System.Windows.Controls;
using Nilce.App.Infrastructure;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public sealed record StartupItemView(string Name, string Status, StartupEntry Entry);

public partial class StartupView : UserControl
{
    public StartupView()
    {
        InitializeComponent();
        IsVisibleChanged += async (_, _) => { if (IsVisible) await LoadAsync(); };
    }

    private async Task LoadAsync()
    {
        var list = await Task.Run(StartupManager.List);
        Grid.ItemsSource = list.Select(e => new StartupItemView(e.Name, e.Enabled ? "Enabled" : "Disabled", e)).ToList();
        Summary.Text = $"{list.Count(e => e.Enabled)} enabled, {list.Count(e => !e.Enabled)} disabled. Disabling stops a program from starting with Windows; it does not uninstall it and can be undone.";
    }

    private async void OnDisable(object s, RoutedEventArgs e) => await Change(false);
    private async void OnEnable(object s, RoutedEventArgs e) => await Change(true);

    private async Task Change(bool enable)
    {
        if (Grid.SelectedItem is not StartupItemView item) { Ui.Info("Select a program first."); return; }
        if (item.Entry.Enabled == enable) { Ui.Info($"{item.Name} is already {(enable ? "enabled" : "disabled")}."); return; }
        if (!enable && !Ui.Confirm($"Stop {item.Name} from starting with Windows?\n\nYou can enable it again here at any time.")) return;
        string? error = await Task.Run(() => StartupManager.SetEnabled(item.Entry, enable));
        if (error is not null)
        {
            if (item.Entry.IsMachineWide && !Ui.IsElevated && Ui.Confirm($"{error}\n\nRestart NILCE as administrator now?")) Ui.RestartAsAdministrator();
            else if (!item.Entry.IsMachineWide || Ui.IsElevated) Ui.Error(error);
        }
        await LoadAsync();
    }
}
