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
                "nav:hardware" => NavHardware, "nav:deepscan" => NavDeep, "nav:optimize" => NavOptimize, "nav:apps" => NavApps, "nav:files" => NavFiles, _ => null,
            };
            if (target is not null) target.IsChecked = true;
        });
    }

    private void OnDeepScanFromOverview(object sender, RoutedEventArgs e)
    {
        NavDeep.IsChecked = true;
        _ = DeepScan.RunScanAsync(new Nilce.Windows.Modules.DeepScanOptions());
    }

    private void OnOptimizeFromOverview(object sender, RoutedEventArgs e) => NavOptimize.IsChecked = true;

    private void OnScanFromOverview(object sender, RoutedEventArgs e)
    {
        NavScan.IsChecked = true;
        if (_vm.StartScanCommand.CanExecute(null)) _vm.StartScanCommand.Execute(null);
    }

    /// <summary>CI/documentation helper: shows each screen in turn and saves a PNG of the real window.</summary>
    public async Task CaptureScreensAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        await Task.Delay(4000);
        var navs = new List<System.Windows.Controls.RadioButton>();
        void Walk(DependencyObject o)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(o); i++)
            {
                var c = System.Windows.Media.VisualTreeHelper.GetChild(o, i);
                if (c is System.Windows.Controls.RadioButton rb && rb.GroupName == "nav") navs.Add(rb);
                Walk(c);
            }
        }
        Walk(this);
        int n = 0;
        foreach (var rb in navs)
        {
            rb.IsChecked = true;
            if (rb == NavScan) { OnScanFromOverview(this, new RoutedEventArgs()); }
            if (rb == NavDeep) await DeepScan.RunScanAsync(new Nilce.Windows.Modules.DeepScanOptions(IncludeLongChecks: false, IncludeDefenderScan: false));
            if (rb == NavOptimize) await Optimize.RunAllNoPromptAsync();
            await Task.Delay(rb == NavScan ? 30000 : 3500);
            UpdateLayout();
            int w = (int)ActualWidth, h = (int)ActualHeight;
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            var dv = new System.Windows.Media.DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Background, null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new System.Windows.Media.VisualBrush((System.Windows.Media.Visual)Content), null, new Rect(0, 0, w, h));
            }
            bmp.Render(dv);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            string name = new string(rb.Content?.ToString()?.Where(char.IsLetterOrDigit).ToArray() ?? Array.Empty<char>());
            using var fs = File.Create(Path.Combine(dir, $"{++n:00}-{name}.png"));
            enc.Save(fs);
        }
    }
}
