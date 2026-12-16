using System.Windows;
using System.Windows.Threading;
using Nilce.Core;

namespace Nilce.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    public static bool ScreenshotMode { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        var args = e.Args;
        int smoke = Array.FindIndex(args, a => a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase));
        if (smoke >= 0)
        {
            // Headless self-test used by the installer pipeline: real scan, report written, exit code reports success.
            string dir = smoke + 1 < args.Length ? args[smoke + 1] : Path.Combine(Path.GetTempPath(), "nilce-smoke");
            int code;
            try { code = Task.Run(() => ViewModels.MainViewModel.RunHeadlessSmokeTestAsync(dir)).GetAwaiter().GetResult(); }
            catch (Exception ex) { Log.Error("Smoke test failed", ex); code = 1; }
            Shutdown(code);
            return;
        }

        int selftest = Array.FindIndex(args, a => a.Equals("--module-selftest", StringComparison.OrdinalIgnoreCase));
        if (selftest >= 0 && selftest + 1 < args.Length)
        {
            int code;
            try { code = Task.Run(() => Infrastructure.SelfTest.RunAsync(args[selftest + 1])).GetAwaiter().GetResult(); }
            catch (Exception ex) { Log.Error("Module self-test failed", ex); code = 1; }
            Shutdown(code);
            return;
        }

        int shots = Array.FindIndex(args, a => a.Equals("--screenshots", StringComparison.OrdinalIgnoreCase));
        if (shots >= 0 && shots + 1 < args.Length)
        {
            ScreenshotMode = true;
            base.OnStartup(e);
            var win = new MainWindow { Width = 1280, Height = 800, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
            win.Show();
            string outDir = args[shots + 1];
            _ = win.CaptureScreensAsync(outDir).ContinueWith(t =>
            {
                if (t.IsFaulted) Log.Error("Screenshot capture failed", t.Exception);
                Dispatcher.Invoke(() => Shutdown(t.IsFaulted ? 1 : 0));
            });
            return;
        }

        _singleInstance = new Mutex(true, @"Local\NILCE.Professional.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            MessageBox.Show("NILCE is already running. Look for it in the taskbar.", "NILCE Professional", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnUiException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Error("Unhandled exception", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) => { Log.Error("Unobserved task exception", args.Exception); args.SetObserved(); };

        base.OnStartup(e);
        Log.Info($"NILCE {typeof(App).Assembly.GetName().Version} starting");
        new MainWindow().Show();
    }

    private void OnUiException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled UI exception", e.Exception);
        MessageBox.Show(
            $"Something went wrong, but NILCE can keep running.\n\n{e.Exception.Message}\n\nDetails were saved to:\n{Log.CurrentFile}",
            "NILCE Professional", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Info("NILCE exiting");
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
