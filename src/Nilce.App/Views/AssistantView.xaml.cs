using System.Collections.ObjectModel;
using DBitmap = System.Drawing.Bitmap;
using DGraphics = System.Drawing.Graphics;
using System.Drawing.Imaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Nilce.App.Infrastructure;
using Nilce.Core;
using Nilce.Core.Ai;
using Nilce.Windows.Modules;

namespace Nilce.App.Views;

public sealed class ChatMessage
{
    public string Who { get; init; } = "";
    public string Text { get; init; } = "";
    public string Evidence { get; init; } = "";
    public IReadOnlyList<AssistantAction> Actions { get; init; } = Array.Empty<AssistantAction>();
    public Brush Background { get; init; } = Brushes.Transparent;
    public Thickness Margin { get; init; }
}

public partial class AssistantView : UserControl
{
    private readonly ObservableCollection<ChatMessage> _messages = new();
    private readonly OllamaClient _ollama = new();
    private bool _busy, _greeted;

    public AssistantView()
    {
        InitializeComponent();
        Chat.ItemsSource = _messages;
        IsVisibleChanged += async (_, _) =>
        {
            if (!IsVisible || _greeted) return;
            _greeted = true;
            ModeText.Text = "Answers come from real measurements on this computer and work offline. Optional: connect a local Ollama model for fuller explanations. Nothing is sent to the internet. The assistant cannot run commands; it only suggests NILCE tools you click yourself.";
            Add("NILCE AI", "Hi. Ask me about your computer, for example: Why is my computer slow? Why does Windows crash? Which programs use my memory? You can also paste an error code or give me a screenshot of an error.", null, null, false);
            await CheckOllamaAsync();
        };
    }

    private void Add(string who, string text, string? evidence, IReadOnlyList<AssistantAction>? actions, bool user)
    {
        _messages.Add(new ChatMessage
        {
            Who = who, Text = text, Evidence = evidence is null ? "" : "Based on: " + evidence, Actions = actions ?? Array.Empty<AssistantAction>(),
            Background = (Brush)FindResource(user ? "SidebarBg" : "CardBg"),
            Margin = user ? new Thickness(80, 0, 0, 10) : new Thickness(0, 0, 80, 10),
        });
        Chat.ScrollIntoView(_messages[^1]);
    }

    private async Task CheckOllamaAsync()
    {
        var models = await _ollama.ListModelsAsync(CancellationToken.None);
        if (models is null || models.Count == 0)
        {
            UseOllama.IsEnabled = false;
            UseOllama.Content = "Local Ollama model (not detected: install Ollama and pull a model to enable)";
            return;
        }
        Models.ItemsSource = models;
        Models.SelectedItem = models.FirstOrDefault(m => m.Contains("llama3") || m.Contains("qwen") || m.Contains("gemma")) ?? models[0];
    }

    private void OnOllamaToggle(object s, RoutedEventArgs e) => Models.Visibility = UseOllama.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    private void OnKey(object s, KeyEventArgs e) { if (e.Key == Key.Enter) OnSend(s, e); }

    private async void OnSend(object s, RoutedEventArgs e)
    {
        string q = Input.Text.Trim();
        if (q.Length == 0 || _busy) return;
        Input.Clear();
        Add("You", q, null, null, true);
        await AnswerAsync(q, null);
    }

    private async Task AnswerAsync(string question, byte[]? image)
    {
        _busy = true; SendButton.IsEnabled = false;
        try
        {
            var ctx = await AppState.BuildContextAsync();
            var rule = RuleAssistant.Answer(question, ctx);
            string text = rule.Text;
            if (UseOllama.IsChecked == true && Models.SelectedItem is string model)
            {
                Add("NILCE AI", "Thinking with your local model...", null, null, false);
                var facts = OllamaClient.FactsFor(ctx, rule);
                string? ai = await _ollama.ChatAsync(model, question, facts, image is null ? null : new[] { image }, CancellationToken.None);
                _messages.RemoveAt(_messages.Count - 1);
                if (ai is not null) text = ai + "\n\n(Facts checked by NILCE rules:)\n" + rule.Text;
                else text = rule.Text + "\n\n(The local model did not answer, so this is the rule-based answer.)";
            }
            Add("NILCE AI", text, string.Join("; ", rule.Evidence), rule.Actions, false);
        }
        catch (Exception ex) { Log.Error("Assistant", ex); Add("NILCE AI", "Something went wrong while answering: " + ex.Message, null, null, false); }
        finally { _busy = false; SendButton.IsEnabled = true; }
    }

    private async void OnAdvice(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var ctx = await AppState.BuildContextAsync();
            var tips = Advisor.Tips(ctx);
            var actions = tips.Where(t => t.FromMeasurement && t.ActionId is not null).Select(t => new AssistantAction(t.ActionId!, "Open: " + t.Title)).DistinctBy(a => a.Id).ToList();
            Add("NILCE AI", Advisor.Format(tips), "live measurements of this computer", actions, false);
        }
        catch (Exception ex) { Log.Error("Advisor", ex); Add("NILCE AI", "Could not prepare advice: " + ex.Message, null, null, false); }
        finally { _busy = false; }
    }

    private void OnAction(object s, RoutedEventArgs e)
    {
        if (e.OriginalSource is Button { Tag: string id }) AppState.Request(id);
    }

    // ----- screenshots -----
    private async void OnPickImage(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Choose a screenshot", Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dlg.ShowDialog() != true) return;
        await AnalyseImageAsync(dlg.FileName, deleteAfter: false);
    }

    private async void OnCapture(object s, RoutedEventArgs e)
    {
        if (!Ui.Confirm("NILCE will take one screenshot of your main screen and analyse it on this computer only. The picture is deleted right after the analysis and never uploaded.\n\nIt will include anything visible on your screen, so close private windows first. Capture now?")) return;
        string path = Path.Combine(Path.GetTempPath(), $"nilce-capture-{Guid.NewGuid():N}.png");
        try
        {
            Application.Current.MainWindow.WindowState = WindowState.Minimized;
            await Task.Delay(900);
            int w = (int)SystemParameters.PrimaryScreenWidth, h = (int)SystemParameters.PrimaryScreenHeight;
            var dpi = VisualTreeHelper.GetDpi(this);
            int pw = (int)(w * dpi.DpiScaleX), ph = (int)(h * dpi.DpiScaleY);
            using (var bmp = new DBitmap(pw, ph))
            {
                using (var g = DGraphics.FromImage(bmp)) g.CopyFromScreen(0, 0, 0, 0, new System.Drawing.Size(pw, ph));
                bmp.Save(path, ImageFormat.Png);
            }
        }
        catch (Exception ex) { Ui.Error("Could not capture the screen: " + ex.Message); return; }
        finally { Application.Current.MainWindow.WindowState = WindowState.Normal; Application.Current.MainWindow.Activate(); }
        await AnalyseImageAsync(path, deleteAfter: true);
    }

    private async Task AnalyseImageAsync(string path, bool deleteAfter)
    {
        _busy = true; SendButton.IsEnabled = false;
        Add("You", "[screenshot: " + (deleteAfter ? "screen capture" : Path.GetFileName(path)) + "]", null, null, true);
        try
        {
            string? text = null;
            try { text = await OcrService.ReadTextAsync(path); }
            catch (Exception ex) { Log.Warn("OCR failed: " + ex.Message); }

            byte[]? imageBytes = null;
            if (UseOllama.IsChecked == true) imageBytes = await File.ReadAllBytesAsync(path);

            if (string.IsNullOrWhiteSpace(text) && imageBytes is null)
            {
                Add("NILCE AI", "I could not read any text in that picture with Windows' built-in text recognition. Try a sharper screenshot, or turn on a local Ollama vision model (for example llava) so I can look at the picture itself.", null, null, false);
                return;
            }
            string excerpt = string.IsNullOrWhiteSpace(text) ? "" : "Text I read in the picture:\n" + (text!.Length > 500 ? text[..500] + "..." : text) + "\n\n";
            var known = ErrorKnowledge.Find(text ?? "");
            var ctx = await AppState.BuildContextAsync();
            var rule = known.Count > 0 ? RuleAssistant.Answer(text!, ctx) : RuleAssistant.Answer(text ?? "", ctx);
            string body = excerpt + (known.Count > 0 ? rule.Text : "I did not recognise a known Windows error code in the text. " + rule.Text);
            if (UseOllama.IsChecked == true && Models.SelectedItem is string model && imageBytes is not null)
            {
                var ai = await _ollama.ChatAsync(model, "Describe the problem visible in this screenshot and what it likely means.", OllamaClient.FactsFor(ctx, rule), new[] { imageBytes }, CancellationToken.None);
                if (ai is not null) body = ai + "\n\n" + body;
            }
            Add("NILCE AI", body, known.Count > 0 ? string.Join("; ", rule.Evidence) : "OCR text and live readings", rule.Actions, false);
        }
        catch (Exception ex) { Log.Error("Screenshot analysis", ex); Add("NILCE AI", "I could not analyse the image: " + ex.Message, null, null, false); }
        finally
        {
            if (deleteAfter) { try { File.Delete(path); } catch { } }
            _busy = false; SendButton.IsEnabled = true;
        }
    }
}
