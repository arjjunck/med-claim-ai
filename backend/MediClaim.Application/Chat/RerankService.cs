using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace MediClaim.Application.Chat;

/// <summary>One reranked passage: its position in the input list and the model's relevance logit.</summary>
public record RerankResult(int Index, double Logit);

/// <summary>
/// Cross-encoder reranking through NVIDIA's hosted reranker. Retrieval (embeddings + full-text) is fast
/// but scores the question and each chunk separately; a cross-encoder reads them together, which is
/// slower but more accurate, so it is used only on a small candidate set.
/// Configuration: Retrieval:Rerank:Enabled, :Url, :Model.
/// </summary>
public class RerankService
{
    private readonly HttpClient _http;
    private readonly string _url;
    private readonly string _model;

    public RerankService(HttpClient http, IConfiguration configuration)
    {
        _http = http;
        IsEnabled = configuration.GetValue("Retrieval:Rerank:Enabled", false);
        _model = configuration["Retrieval:Rerank:Model"] ?? "nvidia/nemotron-3.5-rerank-8b";
        _url = configuration["Retrieval:Rerank:Url"]
               ?? "https://ai.api.nvidia.com/v1/retrieval/nvidia/nemotron-3.5-rerank-8b/reranking";
    }

    public bool IsEnabled { get; }

    /// <summary>Returns passages ordered from most to least relevant.</summary>
    public async Task<List<RerankResult>> RerankAsync(string query, IReadOnlyList<string> passages, CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            model = _model,
            query = new { text = query },
            passages = passages.Select(text => new { text }).ToArray()
        };

        var response = await _http.PostAsJsonAsync(_url, payload, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException(
                $"Reranker returned {(int)response.StatusCode} for model '{_model}': {body}", null, response.StatusCode);
        }

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        return doc.RootElement.GetProperty("rankings").EnumerateArray()
            .Select(r => new RerankResult(r.GetProperty("index").GetInt32(), r.GetProperty("logit").GetDouble()))
            .OrderByDescending(r => r.Logit)
            .ToList();
    }
}
