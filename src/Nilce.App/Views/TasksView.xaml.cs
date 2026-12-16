using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Nilce.Core.Tasks;

namespace Nilce.App.Views;

public partial class TasksView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    public TasksView()
    {
        InitializeComponent();
        TaskCenter.Shared.Changed += () => Dispatcher.BeginInvoke(Refresh);
        _timer.Tick += (_, _) => Refresh();
        IsVisibleChanged += (_, _) => { if (IsVisible) { Refresh(); _timer.Start(); } else _timer.Stop(); };
    }

    private void Refresh()
    {
        var rows = TaskCenter.Shared.Snapshot();
        Jobs.ItemsSource = rows;
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is int id) TaskCenter.Shared.Cancel(id);
    }
}
