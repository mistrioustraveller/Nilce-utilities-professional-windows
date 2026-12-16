using System.Windows.Controls;
using Nilce.Core.Files;

namespace Nilce.App.Controls;

/// <summary>Shows a running file scan: the file being looked at, percent complete, files and directories scanned, elapsed time and time left.</summary>
public partial class ScanProgressPanel : UserControl
{
    public ScanProgressPanel() => InitializeComponent();

    public string AnalysedCaption { set => AnalysedLabel.Text = value; }

    public void Reset()
    {
        PhaseText.Text = "Starting..."; PercentText.Text = "0%"; Bar.IsIndeterminate = true; Bar.Value = 0;
        FilesText.Text = "0"; DirsText.Text = "0"; AnalysedText.Text = "0"; TimeText.Text = "00:00"; TimeLabel.Text = "elapsed"; CurrentText.Text = "Scanning: -";
    }

    public void Update(FileScanProgress p)
    {
        PhaseText.Text = p.Phase;
        if (p.Percent is { } pct)
        {
            Bar.IsIndeterminate = false; Bar.Value = pct; PercentText.Text = $"{pct:0}%";
            if (pct >= 5 && pct < 100 && p.Elapsed.TotalSeconds > 3)
            {
                var left = TimeSpan.FromSeconds(p.Elapsed.TotalSeconds * (100 - pct) / pct);
                TimeLabel.Text = $"elapsed, about {(int)left.TotalMinutes}:{left.Seconds:00} left";
            }
            else TimeLabel.Text = "elapsed";
        }
        else
        {
            Bar.IsIndeterminate = true; PercentText.Text = "..."; TimeLabel.Text = "elapsed (counting first)";
        }
        FilesText.Text = p.Files.ToString("N0");
        DirsText.Text = p.Directories.ToString("N0");
        AnalysedText.Text = p.Analysed.ToString("N0");
        TimeText.Text = $"{(int)p.Elapsed.TotalMinutes:00}:{p.Elapsed.Seconds:00}";
        if (p.CurrentPath.Length > 0) { CurrentText.Text = (p.Phase == "Finished" ? "Last folder: " : "Scanning: ") + p.CurrentPath; CurrentText.ToolTip = p.CurrentPath; }
    }
}
