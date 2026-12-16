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
        Loaded += (_, _) => WireTransitions();
        Welcome.IsVisibleChanged += (_, e) => { if (e.NewValue is true) StartWelcomeMotion(); };
    }

    /// <summary>Intro motion: slow zoom on the artwork, pulsing glow behind the logo, a scan line sweeping down,
    /// staggered slide-in of the copy and a breathing glow on the main button. Skipped when animations are off.</summary>
    private void StartWelcomeMotion()
    {
        if (!_vm.AnimationsEnabled) return;
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        var forever = System.Windows.Media.Animation.RepeatBehavior.Forever;

        var zoom = new System.Windows.Media.ScaleTransform(1.0, 1.0);
        WelcomeHero.RenderTransform = zoom;
        var z = new System.Windows.Media.Animation.DoubleAnimation(1.0, 1.06, TimeSpan.FromSeconds(14)) { AutoReverse = true, RepeatBehavior = forever };
        zoom.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, z);
        zoom.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, z);

        WelcomeGlow.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.25, 0.8, TimeSpan.FromSeconds(2.4))
        { AutoReverse = true, RepeatBehavior = forever, EasingFunction = new System.Windows.Media.Animation.SineEase() });

        var sweep = new System.Windows.Media.TranslateTransform();
        WelcomeScanLine.RenderTransform = sweep;
        double h = Math.Max(400, Welcome.ActualHeight);
        sweep.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new System.Windows.Media.Animation.DoubleAnimation(0, h, TimeSpan.FromSeconds(5.5)) { RepeatBehavior = forever });

        int i = 0;
        foreach (var child in WelcomeContent.Children.OfType<FrameworkElement>())
        {
            var tt = new System.Windows.Media.TranslateTransform(-36, 0);
            child.RenderTransform = tt;
            var begin = TimeSpan.FromMilliseconds(80 + i * 110);
            child.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(420)) { BeginTime = begin });
            tt.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
                new System.Windows.Media.Animation.DoubleAnimation(-36, 0, TimeSpan.FromMilliseconds(520)) { BeginTime = begin, EasingFunction = ease });
            i++;
        }

        if (WelcomeStartBtn.Effect is System.Windows.Media.Effects.DropShadowEffect glow)
            glow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty,
                new System.Windows.Media.Animation.DoubleAnimation(6, 28, TimeSpan.FromSeconds(1.3)) { AutoReverse = true, RepeatBehavior = forever, BeginTime = TimeSpan.FromMilliseconds(900) });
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
                "nav:hardware" => NavHardware, "nav:deepscan" => NavDeep, "nav:optimize" => NavOptimize, "nav:apps" => NavApps, "nav:updates" => NavUpdates, "nav:tasks" => NavTasks, "nav:aiguard" => NavGuard, "nav:aidoctor" => NavDoctor, "nav:ailab" => NavAiLab, "nav:files" => NavFiles, _ => null,
            };
            if (target is not null) target.IsChecked = true;
        });
    }

    private void WireTransitions()
    {
        if (!_vm.AnimationsEnabled || Content is not System.Windows.Controls.Grid root) return;
        foreach (var el in root.Children.OfType<FrameworkElement>().Where(x => System.Windows.Controls.Grid.GetColumn(x) == 1 && x is not System.Windows.Controls.Grid))
        {
            var target = el;
            target.IsVisibleChanged += (_, e) =>
            {
                if (e.NewValue is true)
                {
                    target.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
                    var slide = new System.Windows.Media.TranslateTransform(0, 16);
                    target.RenderTransform = slide;
                    slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                        new System.Windows.Media.Animation.DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(320))
                        { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
                }
            };
        }
    }

    private void OnNavSearch(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        string q = NavSearch.Text.Trim();
        NavSearchHint.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (UIElement child in NavPanel.Children)
        {
            if (child is System.Windows.Controls.RadioButton rb)
                rb.Visibility = q.Length == 0 || (rb.Content?.ToString() ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
            else child.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed; // section headers
        }
    }

    private void OnNavSearchKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape) { NavSearch.Clear(); return; }
        if (e.Key != System.Windows.Input.Key.Enter) return;
        var first = NavPanel.Children.OfType<System.Windows.Controls.RadioButton>().FirstOrDefault(r => r.Visibility == Visibility.Visible);
        if (first is not null) { first.IsChecked = true; NavSearch.Clear(); }
    }

    private void OnWelcomeLight(object sender, RoutedEventArgs e) => SetTheme(true);
    private void OnWelcomeDark(object sender, RoutedEventArgs e) => SetTheme(false);

    private void SetTheme(bool light)
    {
        Infrastructure.ThemeManager.Apply(light);
        _vm.Settings.Theme = light ? "Light" : "Dark";
        try { _vm.Settings.Save(); } catch (Exception ex) { Nilce.Core.Log.Warn("Could not save theme: " + ex.Message); }
    }

    private void OnShortcut(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control)) return;
        if (e.Key == System.Windows.Input.Key.K) { NavSearch.Focus(); e.Handled = true; return; }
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
            if (rb == NavAiLab) await AiLab.AnalyzeAsync();
            if (rb == NavUpdates) await Updates.CheckAsync();
            if (rb == NavGuard) { await AiGuard.ScanAsync(); await AiGuard.FileScanAsync(new[] { Path.GetTempPath() }, 25); }
            if (rb == NavDoctor) await AiDoctor.DiagnoseAsync("my computer is slow and I get pop-up ads");
            await Task.Delay(rb == NavScan ? 30000 : 3500);
            string name = new string(rb.Content?.ToString()?.Where(char.IsLetterOrDigit).ToArray() ?? Array.Empty<char>());
            Shot(name);
        }
        Infrastructure.ThemeManager.Apply(true);
        foreach (var rb in new[] { NavOverview, NavDeep, NavOptimize, NavSecurity, NavAiLab, NavGuard, NavDoctor, NavAssistant })
        {
            rb.IsChecked = true; await Task.Delay(2500);
            Shot("LIGHT-" + new string(rb.Content?.ToString()?.Where(char.IsLetterOrDigit).ToArray() ?? Array.Empty<char>()));
        }
    }
}
