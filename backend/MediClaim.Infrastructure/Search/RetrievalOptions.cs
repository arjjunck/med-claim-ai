namespace MediClaim.Infrastructure.Search;

/// <summary>Settings for retrieval, bound from the "Retrieval" configuration section.</summary>
public class RetrievalOptions
{
    public const string SectionName = "Retrieval";

    /// <summary>How many chunks to send to the LLM.</summary>
    public int TopK { get; set; } = 5;

    /// <summary>How many candidates hybrid search returns before reranking narrows them to <see cref="TopK"/>.</summary>
    public int CandidateCount { get; set; } = 30;

    /// <summary>
    /// Chunks farther than this cosine distance from the question are dropped. If none remain, the app
    /// abstains instead of answering from unrelated text. Null disables the threshold.
    /// Calibrated in docs/benchmarks/relevance-threshold.md.
    /// </summary>
    public double? MaxCosineDistance { get; set; }
}
