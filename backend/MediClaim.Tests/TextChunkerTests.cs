using MediClaim.Application.Documents;

namespace MediClaim.Tests;

public class TextChunkerTests
{
    private readonly TextChunker _chunker = new();

    private static string Words(string prefix, int count) =>
        string.Join(' ', Enumerable.Range(1, count).Select(i => $"{prefix}{i}"));

    [Fact]
    public void SinglePage_ChunkGetsThatPage()
    {
        var text = $"--- Page 1 ---\n{Words("w", 50)}\n";

        var chunks = _chunker.ChunkWithPages(text);

        Assert.Single(chunks);
        Assert.Equal("1", chunks[0].SourcePage);
        Assert.DoesNotContain("Page", chunks[0].Content);
    }

    [Fact]
    public void ChunkSpanningTwoPages_GetsPageRange()
    {
        var text = $"--- Page 1 ---\n{Words("a", 30)}\n--- Page 2 ---\n{Words("b", 30)}\n";

        var chunks = _chunker.ChunkWithPages(text);

        Assert.Single(chunks);
        Assert.Equal("1-2", chunks[0].SourcePage);
    }

    [Fact]
    public void LongDocument_LaterChunksGetLaterPages()
    {
        var text = $"--- Page 1 ---\n{Words("a", 300)}\n--- Page 2 ---\n{Words("b", 300)}\n";

        var chunks = _chunker.ChunkWithPages(text);

        Assert.Equal("1", chunks[0].SourcePage);
        Assert.Equal("2", chunks[^1].SourcePage);
        Assert.Contains(chunks, c => c.SourcePage == "1-2");
    }

    [Fact]
    public void TextWithoutMarkers_HasNoPage()
    {
        var chunks = _chunker.ChunkWithPages(Words("w", 50));

        Assert.Single(chunks);
        Assert.Null(chunks[0].SourcePage);
    }

    [Fact]
    public void OnlyPageMarkers_ProducesNoChunks()
    {
        var chunks = _chunker.ChunkWithPages("--- Page 1 ---\n\n--- Page 2 ---\n");

        Assert.Empty(chunks);
    }

    [Fact]
    public void Chunk_StillReturnsPlainStrings()
    {
        var chunks = _chunker.Chunk($"--- Page 1 ---\n{Words("w", 50)}");

        Assert.Single(chunks);
        Assert.StartsWith("w1 w2", chunks[0]);
    }
}

public class SectionChunkerTests
{
    private readonly TextChunker _chunker = new();

    private static string Words(string prefix, int count) =>
        string.Join(' ', Enumerable.Range(1, count).Select(i => $"{prefix}{i}"));

    [Fact]
    public void EachNumberedSectionBecomesItsOwnChunk()
    {
        var text = $"--- Page 1 ---\n1. Coverage\n{Words("a", 60)}\n2. Exclusions\n{Words("b", 60)}\n";

        var chunks = _chunker.ChunkBySections(text);

        Assert.Equal(2, chunks.Count);
        Assert.StartsWith("1. Coverage", chunks[0].Content);
        Assert.StartsWith("2. Exclusions", chunks[1].Content);
        Assert.DoesNotContain("b1", chunks[0].Content);
    }

    [Fact]
    public void ShortSectionsAreMergedIntoTheNextOne()
    {
        var text = $"Title line\n1. Overview\n{Words("a", 10)}\n2. Details\n{Words("b", 60)}\n";

        var chunks = _chunker.ChunkBySections(text);

        Assert.Single(chunks);
        Assert.Contains("a10", chunks[0].Content);
        Assert.Contains("b60", chunks[0].Content);
    }

    [Fact]
    public void LongSectionsAreSplitAndLaterPiecesRepeatTheHeading()
    {
        var text = $"1. Covered Services\n{Words("w", 700)}\n";

        var chunks = _chunker.ChunkBySections(text, maxWords: 300, overlapWords: 40);

        Assert.True(chunks.Count >= 3);
        Assert.StartsWith("1. Covered Services", chunks[0].Content);
        Assert.All(chunks.Skip(1), c => Assert.StartsWith("1. Covered Services (continued):", c.Content));
        Assert.Contains("w700", chunks[^1].Content);
    }

    [Fact]
    public void SectionsTrackTheirPages()
    {
        var text = $"--- Page 1 ---\n1. Coverage\n{Words("a", 50)}\n--- Page 2 ---\n{Words("a", 10)}\n2. Exclusions\n{Words("b", 50)}\n";

        var chunks = _chunker.ChunkBySections(text);

        Assert.Equal("1-2", chunks[0].SourcePage);
        Assert.Equal("2", chunks[1].SourcePage);
    }

    [Theory]
    [InlineData("Service Coverage Rule Limit")]
    [InlineData("1. This sentence ends with a full stop.")]
    [InlineData("2024 was a year")]
    public void TableHeadersAndSentencesAreNotHeadings(string line)
    {
        var text = $"1. Real Heading\n{Words("a", 50)}\n{line}\n{Words("b", 50)}\n";

        Assert.Single(_chunker.ChunkBySections(text));
    }
}
