using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NotchFlow.Services.Storage;

namespace NotchFlow.Services.AI;

public enum AiProvider
{
    OpenAI,
    Gemini,
    Claude,
    Ollama
}

/// <summary>
/// Real BYOK + Local Ollama AI assistant client. API keys are encrypted via Windows DPAPI.
/// </summary>
public sealed class AiAssistantService : IDisposable
{
    private readonly HttpClient       _http  = new() { Timeout = TimeSpan.FromSeconds(45) };
    private readonly SecureTokenStore _store = new();

    private const string KeyPrefix = "ai_key_";

    public void SaveApiKey(AiProvider provider, string apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            _store.Delete(KeyPrefix + provider);
        else
            _store.Save(KeyPrefix + provider, apiKey.Trim());
    }

    public string? LoadApiKey(AiProvider provider) => _store.Load(KeyPrefix + provider);

    public bool HasApiKey(AiProvider provider) =>
        provider == AiProvider.Ollama || !string.IsNullOrWhiteSpace(LoadApiKey(provider));

    public async Task<string> AskAsync(AiProvider provider, string prompt, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(prompt))
            return "Enter a prompt or use Clipboard to analyze text.";

        var key = LoadApiKey(provider);
        if (provider != AiProvider.Ollama && string.IsNullOrWhiteSpace(key))
        {
            return $"No {provider} API key saved. Open Settings -> AI Assistant to add your key, or switch to local Ollama.";
        }

        return provider switch
        {
            AiProvider.OpenAI => await AskOpenAiAsync(key!, prompt, ct),
            AiProvider.Gemini => await AskGeminiAsync(key!, prompt, ct),
            AiProvider.Claude => await AskClaudeAsync(key!, prompt, ct),
            AiProvider.Ollama => await AskOllamaAsync(prompt, ct),
            _ => "Unsupported AI provider."
        };
    }

    private async Task<string> AskOpenAiAsync(string apiKey, string prompt, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/chat/completions");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        req.Content = new StringContent(JsonSerializer.Serialize(new
        {
            model = "gpt-4o-mini",
            messages = new[]
            {
                new { role = "system", content = "Be concise and clear — answers appear inside a compact desktop notch HUD." },
                new { role = "user", content = prompt }
            },
            max_tokens = 450
        }), Encoding.UTF8, "application/json");

        var resp = await _http.SendAsync(req, ct);
        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) return $"OpenAI error ({(int)resp.StatusCode}): {ExtractErrorMessage(raw)}";

        var json = JsonNode.Parse(raw);
        return json?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()?.Trim() ?? "Empty response.";
    }

    private async Task<string> AskGeminiAsync(string apiKey, string prompt, CancellationToken ct)
    {
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent?key={Uri.EscapeDataString(apiKey)}";
        var payload = JsonSerializer.Serialize(new
        {
            contents = new[]
            {
                new { parts = new[] { new { text = $"Be concise (max 4 sentences when possible):\n{prompt}" } } }
            }
        });
        var resp = await _http.PostAsync(url, new StringContent(payload, Encoding.UTF8, "application/json"), ct);
        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) return $"Gemini error ({(int)resp.StatusCode}): {ExtractErrorMessage(raw)}";

        var json = JsonNode.Parse(raw);
        return json?["candidates"]?[0]?["content"]?["parts"]?[0]?["text"]?.GetValue<string>()?.Trim() ?? "Empty response.";
    }

    private async Task<string> AskClaudeAsync(string apiKey, string prompt, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
        req.Headers.Add("x-api-key", apiKey);
        req.Headers.Add("anthropic-version", "2023-06-01");
        req.Content = new StringContent(JsonSerializer.Serialize(new
        {
            model = "claude-3-5-sonnet-latest",
            max_tokens = 450,
            system = "Be concise — answers appear inside a compact desktop notch HUD.",
            messages = new[] { new { role = "user", content = prompt } }
        }), Encoding.UTF8, "application/json");

        var resp = await _http.SendAsync(req, ct);
        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) return $"Claude error ({(int)resp.StatusCode}): {ExtractErrorMessage(raw)}";

        var json = JsonNode.Parse(raw);
        return json?["content"]?[0]?["text"]?.GetValue<string>()?.Trim() ?? "Empty response.";
    }

    private async Task<string> AskOllamaAsync(string prompt, CancellationToken ct)
    {
        try
        {
            var payload = JsonSerializer.Serialize(new { model = "llama3.2", prompt, stream = false });
            var resp = await _http.PostAsync("http://localhost:11434/api/generate", new StringContent(payload, Encoding.UTF8, "application/json"), ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode) return $"Ollama error ({(int)resp.StatusCode}): {ExtractErrorMessage(raw)}";

            var json = JsonNode.Parse(raw);
            return json?["response"]?.GetValue<string>()?.Trim() ?? "Empty response.";
        }
        catch (HttpRequestException)
        {
            return "Local Ollama is not running on http://localhost:11434. Start Ollama or enter an API key in Settings.";
        }
    }

    private static string ExtractErrorMessage(string raw)
    {
        try
        {
            var node = JsonNode.Parse(raw);
            return node?["error"]?["message"]?.GetValue<string>() ?? raw[..Math.Min(raw.Length, 140)];
        }
        catch
        {
            return raw[..Math.Min(raw.Length, 140)];
        }
    }

    public void Dispose() => _http.Dispose();
}
