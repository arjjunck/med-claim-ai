using Microsoft.Extensions.Configuration;
using System.Net.Http.Json;
using System.Text.Json;

namespace MediClaim.Application.Chat;

public class EmbeddingService
{
    private readonly HttpClient _http;
    private readonly string _model;
    private readonly string _baseUrl;

    // HttpClient comes from IHttpClientFactory (see Program.cs): pooled connections, API key header,
    // retries with exponential backoff and jitter, timeouts and a circuit breaker.
    public EmbeddingService(HttpClient http, IConfiguration configuration)
    {
        _http = http;
        _model = configuration["OpenAI:EmbeddingModel"] ?? "nvidia/nemotron-3.5-embed-1b";
        _baseUrl = configuration["OpenAI:BaseUrl"] ?? "https://integrate.api.nvidia.com/v1/embeddings";
    }

    /// <summary>The embedding model in use; stored with every chunk.</summary>
    public string Model => _model;

    public async Task<float[]> EmbedAsync(string text, EmbeddingInputType inputType)
    {
        var payload = new { input = text, model = _model, input_type = ToApiValue(inputType) };
        var response = await _http.PostAsJsonAsync(_baseUrl, payload);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return doc.RootElement
            .GetProperty("data")[0]
            .GetProperty("embedding")
            .EnumerateArray()
            .Select(e => e.GetSingle())
            .ToArray();
    }

    public async Task<float[][]> EmbedBatchAsync(IReadOnlyList<string> texts, EmbeddingInputType inputType)
    {
        var payload = new { input = texts, model = _model, input_type = ToApiValue(inputType) };
        var response = await _http.PostAsJsonAsync(_baseUrl, payload);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return doc.RootElement
            .GetProperty("data")
            .EnumerateArray()
            .OrderBy(item => item.GetProperty("index").GetInt32())
            .Select(item => item.GetProperty("embedding").EnumerateArray()
                .Select(e => e.GetSingle()).ToArray())
            .ToArray();
    }

    private static string ToApiValue(EmbeddingInputType inputType) => inputType switch
    {
        EmbeddingInputType.Query => "query",
        EmbeddingInputType.Passage => "passage",
        _ => throw new ArgumentOutOfRangeException(nameof(inputType), inputType, null)
    };
}