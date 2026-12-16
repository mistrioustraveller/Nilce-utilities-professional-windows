using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nilce.Core.Ai;

/// <summary>
/// Optional connection to a local Ollama server (http://localhost:11434). Nothing leaves the computer.
/// The model only produces explanatory text: it has no tools and cannot run anything.
/// </summary>
public sealed class OllamaClient
{
    private readonly HttpClient _http;
    public OllamaClient(HttpClient? http = null, string baseUrl = "http://localhost:11434")
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        BaseUrl = baseUrl.TrimEnd('/');
    }
    public string BaseUrl { get; }

    public async Task<IReadOnlyList<string>?> ListModelsAsync(CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync($"{BaseUrl}/api/tags", ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var node = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            return node?["models"]?.AsArray().Select(m => m?["name"]?.ToString() ?? "").Where(n => n.Length > 0).ToList() ?? new List<string>();
        }
        catch (Exception) { return null; } // not installed or not running
    }

    public const string SystemPrompt =
        "You are NILCE AI, a careful Windows troubleshooting assistant inside a PC maintenance app. " +
        "Use ONLY the facts in the provided context; if the context does not contain something, say it is unknown. " +
        "Explain in simple language. Never invent measurements. Never tell the user to run commands, edit the registry or disable security software. " +
        "Recommend only these in-app tools by name: Smart Scan, Process Manager, Startup Manager, Junk Cleanup, Windows Repair, Network Diagnostics, Security Center, Threat Check, Performance Center, Hardware, Installed Apps. " +
        "Keep answers under 180 words.";

    /// <summary>Asks the model to explain the verified facts. Returns null if Ollama is unavailable.</summary>
    public async Task<string?> ChatAsync(string model, string question, string verifiedFacts, IReadOnlyList<byte[]>? images, CancellationToken ct)
    {
        var user = new JsonObject
        {
            ["role"] = "user",
            ["content"] = $"Facts measured on this computer (trusted):\n{verifiedFacts}\n\nQuestion: {question}",
        };
        if (images is { Count: > 0 }) user["images"] = new JsonArray(images.Select(i => (JsonNode)JsonValue.Create(Convert.ToBase64String(i))!).ToArray());
        var body = new JsonObject
        {
            ["model"] = model,
            ["stream"] = false,
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = SystemPrompt }, user),
            ["options"] = new JsonObject { ["temperature"] = 0.2 },
        };
        try
        {
            using var resp = await _http.PostAsync($"{BaseUrl}/api/chat", new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json"), ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var node = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            return node?["message"]?["content"]?.ToString()?.Trim();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return null; }
    }

    public static string FactsFor(AssistantContext c, AssistantAnswer rule)
    {
        var sb = new System.Text.StringBuilder();
        if (c.Machine is { } m) sb.AppendLine($"Computer: {m.OsDescription}, {m.ProcessorName}, {m.TotalMemoryBytes / (1024.0 * 1024 * 1024):0.0} GB RAM");
        if (c.Health is double h) sb.AppendLine($"Health score {h:0}/100");
        if (c.Performance is double p) sb.AppendLine($"Performance score {p:0}/100");
        foreach (var e in rule.Evidence) sb.AppendLine("Evidence: " + e);
        sb.AppendLine("Draft answer from deterministic rules: " + rule.Text);
        return sb.ToString();
    }
}
