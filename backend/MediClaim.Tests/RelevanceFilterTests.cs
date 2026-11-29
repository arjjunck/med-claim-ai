using MediClaim.Infrastructure.Search;

namespace MediClaim.Tests;

public class RelevanceFilterTests
{
    private static ScoredChunk Chunk(int index, double distance) =>
        new(Guid.NewGuid(), index, "1", $"chunk {index}", distance);

    [Fact]
    public void Drops_chunks_farther_than_the_threshold()
    {
        var chunks = new[] { Chunk(1, 0.42), Chunk(2, 0.89), Chunk(3, 0.95) };

        var kept = RelevanceFilter.Apply(chunks, maxCosineDistance: 0.90);

        Assert.Equal(new[] { 1, 2 }, kept.Select(c => c.ChunkIndex));
    }

    [Fact]
    public void Returns_nothing_when_every_chunk_is_too_far_so_the_app_can_abstain()
    {
        var chunks = new[] { Chunk(1, 0.99), Chunk(2, 1.01) };

        Assert.Empty(RelevanceFilter.Apply(chunks, maxCosineDistance: 0.90));
    }

    [Fact]
    public void Keeps_everything_when_the_threshold_is_disabled()
    {
        var chunks = new[] { Chunk(1, 0.2), Chunk(2, 1.5) };

        Assert.Equal(2, RelevanceFilter.Apply(chunks, maxCosineDistance: null).Count);
    }

    [Fact]
    public void Keeps_unscored_keyword_fallback_chunks()
    {
        var chunks = new[] { Chunk(1, double.NaN) };

        Assert.Single(RelevanceFilter.Apply(chunks, maxCosineDistance: 0.90));
    }
}
