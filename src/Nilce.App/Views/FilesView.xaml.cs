using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.Files;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public sealed class FileRow : INotifyPropertyChanged
{
    public FileRow(string group, FoundFile f, bool selected) { Group = group; File = f; _selected = selected; }
    public FoundFile File { get; }
    public string Group { get; }
    public string Path => File.Path;
    public string SizeText => Ui.Size(File.Bytes);
    public string Modified => File.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd");
    private bool _selected;
    public bool Selected { get => _selected; set { _selected = value; PropertyChanged?.Invoke(this, new(nameof(Selected))); } }
    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class FilesView : UserControl
{
    private string _root = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private List<FileRow> _rows = new();
    private bool _busy;

    public FilesView()
    {
        InitializeComponent();
        Summary.Text = $"Folder: {_root}. Choose a folder and press Search. Nothing is deleted without your confirmation.";
    }

    private void OnChoose(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Choose a folder to search", InitialDirectory = _root };
        if (dlg.ShowDialog() == true) { _root = dlg.FolderName; Summary.Text = $"Folder: {_root}"; }
    }

    private void OnMode(object s, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _rows = new(); Grid.ItemsSource = null; TrashButton.IsEnabled = false;
        Summary.Text = $"Folder: {_root}. Press Search.";
    }

    private async void OnSearch(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true; ScanButton.IsEnabled = false; TrashButton.IsEnabled = false;
        bool dup = ModeDup.IsChecked == true;
        Summary.Text = "Searching... this can take a while for large folders.";
        ScanPanel.Visibility = Visibility.Visible; ScanPanel.Reset();
        var progress = new Progress<Nilce.Core.Files.FileScanProgress>(ScanPanel.Update);
        try
        {
            if (!dup)
            {
                var found = await Task.Run(() => FileFinder.FindLargeWithProgress(new[] { _root }, 100L * 1024 * 1024, 200, progress, CancellationToken.None));
                _rows = found.Select(f => new FileRow("", f, false)).ToList();
                Summary.Text = found.Count == 0 ? "No files of 100 MB or more found here." : $"{found.Count} files of 100 MB or more, {Ui.Size(found.Sum(f => f.Bytes))} in total. Tick files to move to the Recycle Bin.";
            }
            else
            {
                var groups = await Task.Run(() => FileFinder.FindDuplicatesWithProgress(new[] { _root }, 1024 * 1024, progress, CancellationToken.None));
                _rows = new();
                int n = 1;
                foreach (var g in groups)
                {
                    bool first = true;
                    foreach (var f in g.Files) { _rows.Add(new FileRow(n.ToString(), f, !first)); first = false; } // keep the oldest copy
                    n++;
                }
                Summary.Text = groups.Count == 0 ? "No duplicate files of 1 MB or more found here." : $"{groups.Count} groups of identical files (verified by full SHA-256), {Ui.Size(groups.Sum(g => g.Wasted))} could be recovered. The oldest copy of each is kept unticked.";
            }
            Grid.ItemsSource = _rows;
            TrashButton.IsEnabled = _rows.Count > 0;
        }
        catch (Exception ex) { Log.Error("File search", ex); Summary.Text = "Search failed: " + ex.Message; }
        finally { _busy = false; ScanButton.IsEnabled = true; }
    }

    private async void OnTrash(object s, RoutedEventArgs e)
    {
        Grid.CommitEdit(DataGridEditingUnit.Row, true);
        var chosen = _rows.Where(r => r.Selected).ToList();
        if (chosen.Count == 0) { Ui.Info("Tick at least one file."); return; }
        // Never let a duplicate group lose every copy.
        var allTicked = chosen.Where(r => r.Group != "").GroupBy(r => r.Group).Where(g => g.Count() == _rows.Count(r => r.Group == g.Key)).Select(g => g.Key).ToHashSet();
        if (allTicked.Count > 0)
        {
            Ui.Error($"Group(s) {string.Join(", ", allTicked.Take(5))} have every copy ticked. Untick at least one copy in each group so you keep a file.");
            return;
        }
        long bytes = chosen.Sum(r => r.File.Bytes);
        if (!Ui.Confirm($"Move {chosen.Count} file(s), {Ui.Size(bytes)}, to the Recycle Bin?\n\nYou can restore them from the Recycle Bin until you empty it.")) return;
        int ok = 0; var errors = new List<string>();
        await Task.Run(() => { foreach (var r in chosen) { var err = RecycleSender.Send(r.Path); if (err is null) ok++; else errors.Add($"{r.Path}: {err}"); } });
        Log.Info($"Moved {ok} of {chosen.Count} files to the Recycle Bin");
        _rows = _rows.Where(r => !(r.Selected && !errors.Any(x => x.StartsWith(r.Path)))).ToList();
        Grid.ItemsSource = null; Grid.ItemsSource = _rows;
        Summary.Text = $"Moved {ok} file(s) to the Recycle Bin." + (errors.Count > 0 ? $" {errors.Count} could not be moved (in use or protected)." : "");
    }
}
