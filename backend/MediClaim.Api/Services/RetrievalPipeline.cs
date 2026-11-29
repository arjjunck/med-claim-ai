using System.Diagnostics;
using MediClaim.Application.Chat;
using MediClaim.Infrastructure.Search;
using Microsoft.Extensions.Options;

namespace MediClaim.Api.Services;

public record RetrievalResult(
    List<ScoredChunk> Chunks,
    int CandidateCount,
    double BestDistance,
    bool Reranked,
    double EmbedMs,
    double SearchMs,
    double RerankMs);

/// <summary>
/// Question -> chunks for the prompt:
/// 1. embed the question (query side of the asymmetric model)
/// 2. hybrid search: vector + full-text, fused with RRF, up to CandidateCount candidates
/// 3. drop candidates farther than MaxCosineDistance; if none remain the caller abstains
/// 4. rerank the survivors with a cross-encoder (optional; on failure the RRF order is kept)
/// 5. keep TopK
/// If the embedding call fails, step 2 falls back to full-text only.
/// </summary>
public class RetrievalPipeline
{
    private readonly EmbeddingService _embeddings;
    private readonly HybridSearchService _search;
    private readonly RerankService _reranker;
    private readonly RetrievalOptions _options;
    private readonly ILogger<RetrievalPipeline> _logger;

    public RetrievalPipeline(
        EmbeddingService embeddings,
        HybridSearchService search,
        RerankService reranker,
        IOptions<RetrievalOptions> options,
        ILogger<RetrievalPipeline> logger)
    {
        _embeddings = embeddings;
        _search = search;
        _reranker = reranker;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<RetrievalResult> RetrieveAsync(string question, Guid documentId, CancellationToken cancellationToken = default)
    {
        using var activity = RagTelemetry.Source.StartActivity("rag.retrieve");
        activity?.SetTag("rag.document_id", documentId);
        activity?.SetTag("rag.top_k", _options.TopK);
        double embedMs = 0, rerankMs = 0;
        List<ScoredChunk> candidates;
        var searchStarted = Stopwatch.GetTimestamp();

        try
        {
            var embedStarted = Stopwatch.GetTimestamp();
            var queryEmbedding = await _embeddings.EmbedAsync(question, EmbeddingInputType.Query);
            embedMs = Stopwatch.GetElapsedTime(embedStarted).TotalMilliseconds;

            searchStarted = Stopwatch.GetTimestamp();
            candidates = await _search.SearchAsync(question, queryEmbedding, documentId, _options.CandidateCount, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Embedding request failed; falling back to full-text search only.");
            searchStarted = Stopwatch.GetTimestamp();
            candidates = await _search.KeywordSearchAsync(question, documentId, _options.CandidateCount, cancellationToken);
        }
        var searchMs = Stopwatch.GetElapsedTime(searchStarted).TotalMilliseconds;

        var scored = candidates.Where(c => !double.IsNaN(c.Distance)).ToList();
        var bestDistance = scored.Count > 0 ? scored.Min(c => c.Distance) : double.NaN;
        var relevant = RelevanceFilter.Apply(candidates, _options.MaxCosineDistance);

        var reranked = false;
        if (_reranker.IsEnabled && relevant.Count > 1)
        {
            var rerankStarted = Stopwatch.GetTimestamp();
            try
            {
                var order = await _reranker.RerankAsync(question, relevant.Select(c => c.Content).ToList(), cancellationToken);
                relevant = order.Select(r => relevant[r.Index] with { Score = r.Logit }).ToList();
                reranked = true;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or KeyNotFoundException or InvalidOperationException)
            {
                _logger.LogWarning(ex, "Reranking failed; keeping hybrid search order.");
            }
            rerankMs = Stopwatch.GetElapsedTime(rerankStarted).TotalMilliseconds;
        }

        var selected = relevant.Take(_options.TopK).ToList();
        activity?.SetTag("rag.candidates", candidates.Count);
        activity?.SetTag("rag.relevant", relevant.Count);
        activity?.SetTag("rag.best_distance", bestDistance);
        activity?.SetTag("rag.reranked", reranked);
        activity?.SetTag("rag.chunk_ids", string.Join(",", selected.Select(c => c.Id)));
        activity?.SetTag("rag.chunk_scores", string.Join(",", selected.Select(c => c.Score.ToString("F4"))));
        activity?.SetTag("rag.chunk_distances", string.Join(",", selected.Select(c => c.Distance.ToString("F4"))));
        activity?.SetTag("rag.embed_ms", embedMs);
        activity?.SetTag("rag.search_ms", searchMs);
        activity?.SetTag("rag.rerank_ms", rerankMs);
        if (selected.Count == 0) activity?.SetTag("rag.abstained", true);

        return new RetrievalResult(
            selected,
            candidates.Count,
            bestDistance,
            reranked,
            embedMs,
            searchMs,
            rerankMs);
    }
}
