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
        Infrastructure.ThemeManager.Apply(_vm.Settings.Theme == "Light");
        if (!_vm.Settings.FirstRunDone && !App.ScreenshotMode) Welcome.Visibility = Visibility.Visible;
        PreviewKeyDown += OnShortcut;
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

    private void OnShortcut(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control)) return;
        var target = e.Key switch
        {
            System.Windows.Input.Key.D1 => NavOverview, System.Windows.Input.Key.D2 => NavDeep, System.Windows.Input.Key.D3 => NavOptimize,
            System.Windows.Input.Key.D4 => NavSecurity, System.Windows.Input.Key.D5 => NavAssistant, _ => null,
        };
        if (target is null) return;
        target.IsChecked = true; e.Handled = true;
    }

    private void OnToggleTheme(object sender, RoutedEventArgs e)
    {
        Infrastructure.ThemeManager.Apply(!Infrastructure.ThemeManager.IsLight);
        _vm.Settings.Theme = Infrastructure.ThemeManager.IsLight ? "Light" : "Dark";
        try { _vm.Settings.Save(); } catch (Exception ex) { Nilce.Core.Log.Warn("Could not save theme: " + ex.Message); }
    }

    private void CloseWelcome()
    {
        Welcome.Visibility = Visibility.Collapsed;
        _vm.Settings.FirstRunDone = true;
        try { _vm.Settings.Save(); } catch (Exception ex) { Nilce.Core.Log.Warn("Could not save settings: " + ex.Message); }
    }

    private void OnWelcomeClose(object sender, RoutedEventArgs e) => CloseWelcome();

    private void OnWelcomeScan(object sender, RoutedEventArgs e)
    {
        CloseWelcome();
        OnDeepScanFromOverview(sender, e);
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

    public void SetWelcomeVisible(bool v) => Welcome.Visibility = v ? Visibility.Visible : Visibility.Collapsed;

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
        void Shot(string name)
        {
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
            using var fs = File.Create(Path.Combine(dir, $"{++n:00}-{name}.png"));
            enc.Save(fs);
        }
        SetWelcomeVisible(true); await Task.Delay(1500); Shot("FirstRunGuide"); SetWelcomeVisible(false);
        foreach (var rb in navs)
        {
            rb.IsChecked = true;
            if (rb == NavScan) { OnScanFromOverview(this, new RoutedEventArgs()); }
            if (rb == NavDeep) await DeepScan.RunScanAsync(new Nilce.Windows.Modules.DeepScanOptions(IncludeLongChecks: false, IncludeDefenderScan: false));
            if (rb == NavOptimize) await Optimize.RunAllNoPromptAsync();
            await Task.Delay(rb == NavScan ? 30000 : 3500);
            string name = new string(rb.Content?.ToString()?.Where(char.IsLetterOrDigit).ToArray() ?? Array.Empty<char>());
            Shot(name);
        }
        Infrastructure.ThemeManager.Apply(true);
        foreach (var rb in new[] { NavOverview, NavDeep, NavOptimize, NavSecurity, NavAssistant })
        {
            rb.IsChecked = true; await Task.Delay(2500);
            Shot("LIGHT-" + new string(rb.Content?.ToString()?.Where(char.IsLetterOrDigit).ToArray() ?? Array.Empty<char>()));
        }
    }
}
