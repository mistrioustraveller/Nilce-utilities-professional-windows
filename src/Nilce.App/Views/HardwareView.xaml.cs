using System.Windows;
using System.Windows.Controls;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public partial class HardwareView : UserControl
{
    private bool _loaded;
    public HardwareView()
    {
        InitializeComponent();
        IsVisibleChanged += async (_, _) => { if (IsVisible && !_loaded) { _loaded = true; await LoadAsync(); } };
    }

    private async Task LoadAsync()
    {
        Summary.Text = "Reading hardware information from Windows...";
        var rows = await Task.Run(HardwareInventory.Read);
        Grid.ItemsSource = rows;
        Summary.Text = $"{rows.Count} items. Anything Windows does not report is left out rather than guessed.";
    }

    private async void OnRefresh(object s, RoutedEventArgs e) => await LoadAsync();
}
