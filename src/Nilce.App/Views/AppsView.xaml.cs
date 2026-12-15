using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public sealed record AppItem(string Name, string Version, string Publisher, string InstallDate, double SizeMb, InstalledApp App);

public partial class AppsView : UserControl
{
    private List<AppItem> _all = new();
    private bool _loaded;

    public AppsView()
    {
        InitializeComponent();
        IsVisibleChanged += async (_, _) => { if (IsVisible && !_loaded) { _loaded = true; await LoadAsync(); } };
    }

    private async Task LoadAsync()
    {
        Summary.Text = "Reading installed applications...";
        var apps = await Task.Run(AppInventory.List);
        _all = apps.Select(a => new AppItem(a.Name, a.Version, a.Publisher, a.InstallDate, a.SizeBytes / 1048576.0, a)).ToList();
        Apply();
        Summary.Text = $"{_all.Count} applications";
    }

    private void Apply()
    {
        string q = Search.Text.Trim();
        Grid.ItemsSource = q.Length == 0 ? _all : _all.Where(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || a.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void OnFilter(object s, TextChangedEventArgs e) => Apply();

    internal static (string Exe, string Args) SplitCommand(string command)
    {
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            if (end > 0) return (command[1..end], command[(end + 1)..].Trim());
        }
        int exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0) return (command[..(exe + 4)], command[(exe + 4)..].Trim());
        int sp = command.IndexOf(' ');
        return sp > 0 ? (command[..sp], command[(sp + 1)..].Trim()) : (command, "");
    }

    private async void OnUninstall(object s, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not AppItem item) { Ui.Info("Select an application first."); return; }
        if (string.IsNullOrWhiteSpace(item.App.UninstallCommand)) { Ui.Info($"{item.Name} does not provide an uninstaller. Remove it from Windows Settings > Apps."); return; }
        if (!Ui.Confirm($"Uninstall {item.Name}?\n\nNILCE will start the program's own uninstaller. You may see its dialogs and a Windows administrator prompt.")) return;
        try
        {
            // The uninstall command is read from Windows' own registry entry for this program; it is run by the shell so Windows applies normal elevation rules.
            Log.Info($"Starting uninstaller for {item.Name}");
            var (exe, args) = SplitCommand(item.App.UninstallCommand);
            // ShellExecute lets Windows show its normal administrator prompt when the uninstaller needs it.
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = true };
            using var p = Process.Start(psi);
            if (p is not null) await p.WaitForExitAsync();
        }
        catch (Exception ex) { Log.Error("Uninstall", ex); Ui.Error($"Could not start the uninstaller: {ex.Message}"); }
        _loaded = true; await LoadAsync();
    }
}
