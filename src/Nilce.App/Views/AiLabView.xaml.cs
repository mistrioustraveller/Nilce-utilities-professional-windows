using System.Windows;
using System.Windows.Controls;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.Ai;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public partial class AiLabView : UserControl
{
    private PerfReport? _report;
    private Func<string?>? _undo;
    private bool _busy;
    private readonly OllamaClient _ollama = new();
    private string? _model;

    public AiLabView()
    {
        InitializeComponent();
        Loaded += async (_, _) => await CheckOllamaAsync();
    }

    private async Task CheckOllamaAsync()
    {
        var models = await _ollama.ListModelsAsync(CancellationToken.None);
        if (models is null || models.Count == 0) { UseOllama.IsEnabled = false; UseOllama.Content = "Local Ollama model (not detected)"; return; }
        _model = models.FirstOrDefault(m => m.Contains("llama3") || m.Contains("qwen") || m.Contains("gemma")) ?? models[0];
    }

    /// <summary>Runs the analysis; used by the button and by the screenshot mode.</summary>
    public async Task AnalyzeAsync()
    {
        if (_busy) return;
        _busy = true; AnalyzeButton.IsEnabled = false; OptimizeButton.IsEnabled = false;
        try
        {
            PerfInput? input = null;
            var job = await Nilce.Core.Tasks.TaskCenter.Shared.RunAsync("AI Performance analysis", true, async (jobNote, ct) =>
            {
                var ctx = await AppState.BuildContextAsync();
                var settings0 = NilceSettings.Load();
                var note0 = new Progress<string>(m => { Status.Text = m; jobNote.Report(m); });
                input = await PerfProbe.MeasureAsync(ctx, settings0.LastCpuThroughputMBps, note0, ct);
                return "Analysis finished";
            });
            if (input is null) { Status.Text = job.State == Nilce.Core.Tasks.JobState.Cancelled ? "Analysis cancelled." : "Analysis failed: " + job.Message; return; }
            var settings = NilceSettings.Load();
            _report = PerfAnalyst.Analyze(input);
            if (input.ThroughputMBps is { } t) { settings.LastCpuThroughputMBps = t; try { settings.Save(); } catch (Exception ex) { Log.Warn("Could not save settings: " + ex.Message); } }
            Gauge.Value = _report.Score;
            FindingList.ItemsSource = _report.Findings;
            Summary.Text = $"{input.CpuName}: {_report.Summary}";
            Status.Text = $"{input.Cores} cores, {input.Threads} threads. Analysis finished.";
            OptimizeButton.IsEnabled = _report.Findings.Any(f => f.ActionId is "opt:cpu" or "opt:ram");
            if (UseOllama.IsChecked == true && _model is not null)
            {
                Status.Text = "Asking your local model to explain the result...";
                string? ai = await _ollama.ChatAsync(_model, "Explain these processor and PC performance findings in simple words and say what to do first.", _report.Facts, null, CancellationToken.None);
                Status.Text = ai is null ? "The local model did not answer; the rule-based analysis above is complete." : "Local AI explanation: " + ai;
            }
        }
        catch (Exception ex) { Log.Error("AI lab", ex); Status.Text = "Analysis failed: " + ex.Message; }
        finally { _busy = false; AnalyzeButton.IsEnabled = true; }
    }

    private async void OnAnalyze(object s, RoutedEventArgs e) => await AnalyzeAsync();

    private async void OnFinding(object s, RoutedEventArgs e)
    {
        if (((FrameworkElement)s).Tag is not PerfFinding f || f.ActionId is null) return;
        if (f.ActionId.StartsWith("nav:")) { AppState.Request(f.ActionId); return; }
        await RunOptimizerAsync(f.ActionId);
    }

    private async void OnOptimize(object s, RoutedEventArgs e)
    {
        if (_report is null) return;
        var ids = _report.Findings.Select(f => f.ActionId).Where(a => a is "opt:cpu" or "opt:ram").Distinct().ToList();
        if (ids.Count == 0) return;
        if (!Ui.Confirm("The AI optimizer will apply these safe fixes and report the real before and after:\n\n" +
                        string.Join("\n", ids.Select(i => i == "opt:cpu" ? "- Processor: measure, use a faster power plan if available (undoable)" : "- Memory: trim background program memory")) +
                        "\n\nNothing else is changed. Continue?")) return;
        foreach (var id in ids) await RunOptimizerAsync(id!);
        await AnalyzeAsync();
    }

    private async Task RunOptimizerAsync(string id)
    {
        if (_busy) return;
        _busy = true; AnalyzeButton.IsEnabled = false; OptimizeButton.IsEnabled = false;
        try
        {
            Status.Text = id == "opt:cpu" ? "Optimising the processor (two 3-second measurements)..." : "Optimising memory...";
            var step = await Task.Run(() => id == "opt:cpu" ? Optimizer.OptimizeCpuAsync(CancellationToken.None) : Optimizer.OptimizeRamAsync(CancellationToken.None));
            Log.Info($"AI optimize {step.Area}: {step.Before} -> {step.After} | {step.Result}");
            if (step.Undo is not null) { _undo = step.Undo; UndoButton.IsEnabled = true; }
            Status.Text = $"{step.Area}: {step.Before} -> {step.After}. {step.Result}";
        }
        catch (Exception ex) { Log.Error("AI optimize", ex); Status.Text = "Optimisation failed: " + ex.Message; }
        finally { _busy = false; AnalyzeButton.IsEnabled = true; OptimizeButton.IsEnabled = _report is not null; }
    }

    private void OnUndo(object s, RoutedEventArgs e)
    {
        string? err = _undo?.Invoke();
        Status.Text = err ?? "Processor change undone.";
        UndoButton.IsEnabled = err is not null;
    }
}
