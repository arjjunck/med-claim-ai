using MediClaim.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Pgvector;

namespace MediClaim.Infrastructure.Search;

/// <summary>
/// A retrieved chunk. <see cref="Distance"/> is the cosine distance to the question (0 = same direction,
/// NaN when no embedding was available). <see cref="Score"/> is the ranking score used for ordering
/// (Reciprocal Rank Fusion, or a reranker's score after reranking).
/// </summary>
public record ScoredChunk(Guid Id, int ChunkIndex, string? SourcePage, string Content, double Distance, double Score = 0);

/// <summary>
/// Hybrid retrieval: vector search (pgvector, cosine) and Postgres full-text search, each producing a
/// ranked list of candidates, fused with Reciprocal Rank Fusion: score = sum over lists of 1 / (k + rank).
/// RRF needs no score normalisation, so cosine distances and ts_rank values never have to be compared.
/// </summary>
public class HybridSearchService
{
    /// <summary>Standard RRF constant from Cormack et al. (2009); dampens the weight of top ranks.</summary>
    public const int RrfK = 60;

    private readonly MediClaimDbContext _db;

    public HybridSearchService(MediClaimDbContext db)
    {
        _db = db;
    }

    public async Task<List<ScoredChunk>> SearchAsync(
        string question,
        float[] queryEmbedding,
        Guid documentId,
        int candidates,
        CancellationToken cancellationToken = default)
    {
        var query = new HalfVector(queryEmbedding.Select(v => (Half)v).ToArray());

        // Full-text: plainto_tsquery ANDs every word, which almost never matches a whole question,
        // so the terms are OR-ed and ts_rank_cd rewards chunks that match more of them.
        var rows = await _db.Database.SqlQuery<Row>($"""
            WITH terms AS (
                SELECT NULLIF(replace(plainto_tsquery('english', {question})::text, ' & ', ' | '), '') AS t
            ),
            vec AS (
                SELECT c."Id", row_number() OVER (ORDER BY c."Embedding" <=> {query}) AS rank
                FROM "DocumentChunks" c
                WHERE c."DocumentId" = {documentId} AND c."Embedding" IS NOT NULL
                ORDER BY c."Embedding" <=> {query}
                LIMIT {candidates}
            ),
            fts AS (
                SELECT c."Id", row_number() OVER (ORDER BY ts_rank_cd(c."SearchVector", terms.t::tsquery) DESC) AS rank
                FROM "DocumentChunks" c, terms
                WHERE c."DocumentId" = {documentId} AND terms.t IS NOT NULL
                  AND c."SearchVector" @@ terms.t::tsquery
                ORDER BY ts_rank_cd(c."SearchVector", terms.t::tsquery) DESC
                LIMIT {candidates}
            )
            SELECT c."Id", c."ChunkIndex", c."SourcePage", c."Content",
                   COALESCE((c."Embedding" <=> {query})::float8, 'NaN'::float8) AS "Distance",
                   (COALESCE(1.0 / ({RrfK} + vec.rank), 0) + COALESCE(1.0 / ({RrfK} + fts.rank), 0))::float8 AS "Score"
            FROM vec
            FULL OUTER JOIN fts ON fts."Id" = vec."Id"
            JOIN "DocumentChunks" c ON c."Id" = COALESCE(vec."Id", fts."Id")
            ORDER BY "Score" DESC, c."ChunkIndex"
            LIMIT {candidates}
            """).ToListAsync(cancellationToken);

        return rows.Select(r => r.ToScored()).ToList();
    }

    /// <summary>Full-text only, for when the embedding service is unavailable. Distance is NaN.</summary>
    public async Task<List<ScoredChunk>> KeywordSearchAsync(
        string question,
        Guid documentId,
        int candidates,
        CancellationToken cancellationToken = default)
    {
        var rows = await _db.Database.SqlQuery<Row>($"""
            WITH terms AS (
                SELECT NULLIF(replace(plainto_tsquery('english', {question})::text, ' & ', ' | '), '') AS t
            )
            SELECT c."Id", c."ChunkIndex", c."SourcePage", c."Content",
                   'NaN'::float8 AS "Distance",
                   ts_rank_cd(c."SearchVector", terms.t::tsquery)::float8 AS "Score"
            FROM "DocumentChunks" c, terms
            WHERE c."DocumentId" = {documentId} AND terms.t IS NOT NULL
              AND c."SearchVector" @@ terms.t::tsquery
            ORDER BY "Score" DESC, c."ChunkIndex"
            LIMIT {candidates}
            """).ToListAsync(cancellationToken);

        return rows.Select(r => r.ToScored()).ToList();
    }

    // SqlQuery<T> materialises into a type with settable properties named like the SQL columns.
    private sealed class Row
    {
        public Guid Id { get; set; }
        public int ChunkIndex { get; set; }
        public string? SourcePage { get; set; }
        public string Content { get; set; } = "";
        public double Distance { get; set; }
        public double Score { get; set; }

        public ScoredChunk ToScored() => new(Id, ChunkIndex, SourcePage, Content, Distance, Score);
    }
}
