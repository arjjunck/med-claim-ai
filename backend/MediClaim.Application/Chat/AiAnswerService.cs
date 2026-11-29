using Microsoft.Extensions.Configuration;
using System.Net.Http.Json;
using System.Text.Json;

namespace MediClaim.Application.Chat;

public class AiAnswerService
{
    private readonly HttpClient _http;
    private readonly string _model;
    private readonly string _baseUrl;

    // HttpClient comes from IHttpClientFactory (see Program.cs): pooled connections, API key header,
    // retries with exponential backoff and jitter, timeouts and a circuit breaker.
    public AiAnswerService(HttpClient http, IConfiguration configuration)
    {
        _http = http;
        _model = configuration["OpenAI:Model"] ?? "nvidia/nemotron-3.5-lightning-30b-a3b";
        _baseUrl = configuration["OpenAI:ChatUrl"] ?? "https://integrate.api.nvidia.com/v1/chat/completions";
    }

    public async Task<AnswerResult> GenerateAnswerAsync(string userMessage)
    {
        var payload = new
        {
            model = _model,
            messages = new[]
            {
                new { role = "system", content = PromptBuilder.SystemPrompt },
                new { role = "user", content = userMessage }
            },
            // Reasoning models spend part of this budget on reasoning before the answer.
            max_tokens = 4096,
            temperature = 0.2
        };

        var response = await _http.PostAsJsonAsync(_baseUrl, payload);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException(
                $"AI provider returned {(int)response.StatusCode} for model '{_model}': {body}",
                null,
                response.StatusCode);
        }

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var message = doc.RootElement.GetProperty("choices")[0].GetProperty("message");
        int? inputTokens = null, outputTokens = null;
        if (doc.RootElement.TryGetProperty("usage", out var usage))
        {
            if (usage.TryGetProperty("prompt_tokens", out var p)) inputTokens = p.GetInt32();
            if (usage.TryGetProperty("completion_tokens", out var c)) outputTokens = c.GetInt32();
        }

        var content = message.TryGetProperty("content", out var contentElement) &&
                      contentElement.ValueKind == JsonValueKind.String
            ? contentElement.GetString()
            : null;

        var text = string.IsNullOrWhiteSpace(content)
            ? "I could not generate an answer from the document context."
            : content.Trim();
        return new AnswerResult(text, _model, inputTokens, outputTokens);
    }

    /// <summary>
    /// Streams the answer as it is generated (OpenAI-compatible server-sent events). Yields text deltas,
    /// then one final piece carrying token usage. Reasoning tokens (reasoning_content) are not yielded.
    /// ResponseHeadersRead means the resilience timeouts cover connecting, not the whole stream.
    /// </summary>
    public async IAsyncEnumerable<StreamPiece> StreamAnswerAsync(
        string userMessage,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            model = _model,
            messages = new[]
            {
                new { role = "system", content = PromptBuilder.SystemPrompt },
                new { role = "user", content = userMessage }
            },
            max_tokens = 4096,
            temperature = 0.2,
            stream = true,
            stream_options = new { include_usage = true }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl) { Content = JsonContent.Create(payload) };
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException($"AI provider returned {(int)response.StatusCode} for model '{_model}': {body}", null, response.StatusCode);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        int? inputTokens = null, outputTokens = null;

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line["data:".Length..].Trim();
            if (data == "[DONE]") break;

            using var json = JsonDocument.Parse(data);
            var root = json.RootElement;
            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                if (usage.TryGetProperty("prompt_tokens", out var p)) inputTokens = p.GetInt32();
                if (usage.TryGetProperty("completion_tokens", out var c)) outputTokens = c.GetInt32();
            }
            if (root.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0 &&
                choices[0].TryGetProperty("delta", out var delta) &&
                delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String &&
                content.GetString() is { Length: > 0 } text)
            {
                yield return new StreamPiece(text, null);
            }
        }

        yield return new StreamPiece(null, new AnswerResult("", _model, inputTokens, outputTokens));
    }
}
