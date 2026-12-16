using System.Windows;
using System.Windows.Controls;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.Ai;
using Nilce.Core.DeepScan;
using Nilce.Core.Scanning;

namespace Nilce.App.Views;

public partial class AiDoctorView : UserControl
{
    private bool _busy;

    public AiDoctorView() => InitializeComponent();

    private static string Level(Severity s) => s switch
    {
        Severity.Critical => "Critical", Severity.AttentionRequired => "Attention", Severity.OptimizationAvailable => "Can improve", _ => "Not measured",
    };

    private async void OnDiagnose(object s, RoutedEventArgs e) => await DiagnoseAsync(Complaint.Text);

    private async void OnChip(object s, RoutedEventArgs e)
    {
        if (s is Button { Tag: string text }) { Complaint.Text = text; await DiagnoseAsync(text); }
    }

    /// <summary>Also used by the screenshot mode.</summary>
    public async Task DiagnoseAsync(string text)
    {
        if (_busy) return;
        if (string.IsNullOrWhiteSpace(text)) { Ui.Info("Describe the problem first, for example: my PC is slow."); return; }
        _busy = true; FixResult.Text = "Checking your computer...";
        try
        {
            Complaint.Text = text;
            var ctx = await AppState.BuildContextAsync();
            var result = DoctorEngine.Diagnose(text, ctx);
            Understood.Text = result.Understood;
            Evidence.Text = result.Evidence.Count == 0 ? "" : string.Join("\n", result.Evidence.Select(x => "- " + x));
            Findings.Visibility = Visibility.Visible;
            Plan.ItemsSource = result.Plan.Select(p => new ProposalRow(Level(p.Severity), p.Problem, p.Detail, p.ProposedFix, p.Risk, p)).ToList();
            SafeButton.IsEnabled = result.Plan.Any(p => p.Kind is FixKind.Cleanup or FixKind.Optimize);
            FixResult.Text = result.Recognised ? "Press the button on a card to apply that step." : "";
        }
        catch (Exception ex) { Log.Error("AI Doctor", ex); FixResult.Text = "Something went wrong: " + ex.Message; }
        finally { _busy = false; }
    }

    private async void OnFixCard(object s, RoutedEventArgs e)
    {
        if (s is not Button { Tag: ProposalRow row } btn) return;
        btn.IsEnabled = false; FixResult.Text = "Working...";
        try { FixResult.Text = $"{row.Title}: " + await FixExecutor.RunAsync(row.Proposal, CancellationToken.None); }
        catch (Exception ex) { Log.Error("Doctor fix", ex); FixResult.Text = "Failed: " + ex.Message; }
        finally { btn.IsEnabled = true; }
    }

    private async void OnSafe(object s, RoutedEventArgs e)
    {
        if (Plan.ItemsSource is not IEnumerable<ProposalRow> rows) return;
        var safe = rows.Where(r => r.Proposal.Kind is FixKind.Cleanup or FixKind.Optimize).ToList();
        if (safe.Count == 0) return;
        if (!Ui.Confirm("Apply these safe fixes now?\n\n" + string.Join("\n", safe.Select(r => "- " + r.Title)) + "\n\nNothing risky is included. Disk and system repairs stay as separate buttons.")) return;
        SafeButton.IsEnabled = false;
        var done = new List<string>();
        foreach (var r in safe)
        {
            FixResult.Text = "Working on: " + r.Title;
            try { done.Add($"{r.Title}: " + await FixExecutor.RunAsync(r.Proposal, CancellationToken.None)); }
            catch (Exception ex) { Log.Error("Doctor safe fix", ex); done.Add($"{r.Title}: failed ({ex.Message})"); }
        }
        FixResult.Text = string.Join("  ", done);
        SafeButton.IsEnabled = true;
    }
}
