using System.Windows;
using System.Windows.Controls;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.Files;

namespace Nilce.App.Views;

public partial class ShredderView : UserControl
{
    public ShredderView() => InitializeComponent();

    private async void OnChoose(object s, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Choose files to destroy permanently" };
        if (dlg.ShowDialog() != true || dlg.FileNames.Length == 0) return;
        var files = dlg.FileNames;
        string list = string.Join("\n", files.Take(8).Select(f => "- " + System.IO.Path.GetFileName(f))) + (files.Length > 8 ? $"\n...and {files.Length - 8} more" : "");
        if (!Ui.Confirm($"Permanently destroy {files.Length} file(s)?\n\n{list}\n\nThis cannot be undone.")) return;
        Result.Text = "Shredding...";
        int ok = 0; string last = "";
        foreach (var f in files)
        {
            var r = await Task.Run(() => Shredder.Shred(f));
            Log.Info($"Shred {System.IO.Path.GetFileName(f)}: {r.Success}");
            if (r.Success) ok++;
            last = r.Message;
        }
        Result.Text = $"{ok} of {files.Length} file(s) destroyed. {last}";
    }
}
