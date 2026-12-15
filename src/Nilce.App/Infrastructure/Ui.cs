using System.Diagnostics;
using System.Windows;
using Nilce.Core;
using Nilce.Windows.Modules;

namespace Nilce.App.Infrastructure;

public static class Ui
{
    public static bool Confirm(string message, string title = "NILCE Professional") =>
        MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    public static void Info(string message, string title = "NILCE Professional") => MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    public static void Error(string message, string title = "NILCE Professional") => MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    public static bool IsElevated { get; } = ProcessRunner.IsElevated();

    /// <summary>Relaunches NILCE through the normal Windows UAC prompt. If the user declines, NILCE keeps running as it was.</summary>
    public static void RestartAsAdministrator()
    {
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
            Process.Start(psi);
            Application.Current.Dispatcher.BeginInvoke(() => Application.Current.Shutdown());
        }
        catch (System.ComponentModel.Win32Exception) { /* user declined UAC */ }
        catch (Exception ex) { Log.Error("Restart as administrator", ex); Error(ex.Message); }
    }

    public static string Size(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0.0} MB" : bytes >= 1024 ? $"{bytes / 1024.0:0} KB" : $"{bytes} B";
}
