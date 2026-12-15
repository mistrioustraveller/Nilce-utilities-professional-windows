using System.Windows;
using Nilce.App.ViewModels;

namespace Nilce.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        Closed += (_, _) => _vm.Dispose();
        Infrastructure.AppState.ActionRequested += OnAction;
    }

    private void OnAction(string id)
    {
        Dispatcher.Invoke(() =>
        {
            if (id == "scan") { OnScanFromOverview(this, new RoutedEventArgs()); return; }
            var target = id switch
            {
                "nav:processes" => NavProcesses, "nav:startup" => NavStartup, "nav:cleanup" => NavCleanup, "nav:repair" => NavRepair,
                "nav:network" => NavNetwork, "nav:security" => NavSecurity, "nav:threat" => NavThreat, "nav:performance" => NavPerformance,
                "nav:hardware" => NavHardware, "nav:apps" => NavApps, "nav:files" => NavFiles, _ => null,
            };
            if (target is not null) target.IsChecked = true;
        });
    }

    private void OnScanFromOverview(object sender, RoutedEventArgs e)
    {
        NavScan.IsChecked = true;
        if (_vm.StartScanCommand.CanExecute(null)) _vm.StartScanCommand.Execute(null);
    }
}
