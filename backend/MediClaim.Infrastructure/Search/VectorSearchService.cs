using MediClaim.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace MediClaim.Infrastructure.Search;

/// <summary>A retrieved chunk plus how far it is from the question (cosine distance: 0 = same direction, 2 = opposite).</summary>
public record ScoredChunk(Guid Id, int ChunkIndex, string? SourcePage, string Content, double Distance);

public class VectorSearchService
{
    private readonly MediClaimDbContext _db;

    public VectorSearchService(MediClaimDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// Nearest chunks of one document, ranked by Postgres (ORDER BY embedding &lt;=&gt; query LIMIT topK).
    /// Only topK rows leave the database, and the embeddings themselves are never sent back.
    /// </summary>
    public async Task<List<ScoredChunk>> SearchAsync(
        float[] queryEmbedding,
        Guid documentId,
        int topK = 5,
        CancellationToken cancellationToken = default)
    {
        var query = new HalfVector(queryEmbedding.Select(v => (Half)v).ToArray());

        return await _db.DocumentChunks
            .AsNoTracking()
            .Where(c => c.DocumentId == documentId && c.Embedding != null)
            .OrderBy(c => c.Embedding!.CosineDistance(query))
            .Take(topK)
            .Select(c => new ScoredChunk(
                c.Id,
                c.ChunkIndex,
                c.SourcePage,
                c.Content,
                c.Embedding!.CosineDistance(query)))
            .ToListAsync(cancellationToken);
    }
}
