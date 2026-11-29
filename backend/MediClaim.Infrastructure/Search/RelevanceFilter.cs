namespace MediClaim.Infrastructure.Search;

public static class RelevanceFilter
{
    /// <summary>
    /// Keeps chunks within <paramref name="maxCosineDistance"/>. Chunks without a score (NaN, from the
    /// keyword fallback) are kept, because there is nothing to compare.
    /// </summary>
    public static List<ScoredChunk> Apply(IEnumerable<ScoredChunk> chunks, double? maxCosineDistance) =>
        maxCosineDistance is null
            ? chunks.ToList()
            : chunks.Where(c => double.IsNaN(c.Distance) || c.Distance <= maxCosineDistance.Value).ToList();
}
