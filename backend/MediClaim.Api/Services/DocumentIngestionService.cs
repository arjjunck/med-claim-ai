using System.Diagnostics;
using System.Security.Cryptography;
using MediClaim.Application.Chat;
using MediClaim.Application.Documents;
using MediClaim.Application.Privacy;
using MediClaim.Domain.Entities;
using MediClaim.Infrastructure.Data;
using MediClaim.Infrastructure.Documents;
using Microsoft.EntityFrameworkCore;

namespace MediClaim.Api.Services;

public record IngestionOutcome(
    UploadedDocument? Document,
    bool Duplicate,
    int ReplacedVersions,
    int RedactedCount,
    string? Error);

/// <summary>
/// PDF -> stored, searchable chunks: hash (dedupe) -> extract -> redact PII -> chunk -> embed in batches
/// -> version -> save. Used by the synchronous upload endpoint and by the background ingestion worker.
/// </summary>
public class DocumentIngestionService
{
    /// <summary>Chunks per embedding request. One request for a whole large PDF exceeds provider limits.</summary>
    public const int EmbeddingBatchSize = 32;

    public static readonly ActivitySource Activity = new("MediClaim.Ingestion");

    private readonly MediClaimDbContext _db;
    private readonly PdfTextExtractor _extractor;
    private readonly TextChunker _chunker;
    private readonly EmbeddingService _embeddings;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DocumentIngestionService> _logger;

    public DocumentIngestionService(
        MediClaimDbContext db,
        PdfTextExtractor extractor,
        TextChunker chunker,
        EmbeddingService embeddings,
        IConfiguration configuration,
        ILogger<DocumentIngestionService> logger)
    {
        _db = db;
        _extractor = extractor;
        _chunker = chunker;
        _embeddings = embeddings;
        _configuration = configuration;
        _logger = logger;
    }

    public static string HashOf(byte[] content) => Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    public async Task<IngestionOutcome> IngestAsync(Guid userId, string fileName, byte[] content, CancellationToken cancellationToken = default)
    {
        using var activity = Activity.StartActivity("document.ingest");
        var contentHash = HashOf(content);

        // Same file already uploaded (and still active): return it instead of extracting and embedding again.
        var existing = await _db.Documents
            .Include(d => d.Chunks.Take(1))
            .FirstOrDefaultAsync(d => d.UserId == userId && d.ContentHash == contentHash && d.IsActive, cancellationToken);
        if (existing is not null)
        {
            activity?.SetTag("ingest.duplicate", true);
            return new IngestionOutcome(existing, Duplicate: true, 0, 0, null);
        }

        using var stream = new MemoryStream(content);
        var text = _extractor.ExtractText(stream);
        if (string.IsNullOrWhiteSpace(text))
            return Failed("No readable text could be extracted from the PDF.");

        // Redact personal data before anything is chunked, embedded (sent to NVIDIA) or stored.
        var redactedCount = 0;
        if (_configuration.GetValue("Privacy:RedactPii", true))
        {
            var redaction = PiiRedactor.Redact(text);
            text = redaction.Text;
            redactedCount = redaction.Total;
            if (redactedCount > 0)
                _logger.LogInformation("Redacted {Count} personal data items from upload ({Kinds})",
                    redactedCount, string.Join(", ", redaction.Counts.Select(kv => $"{kv.Key}={kv.Value}")));
        }

        // "sections" (default): one chunk per numbered section. "fixed": 220-word windows, 40 overlap.
        var chunks = _configuration["Chunking:Strategy"] == "fixed"
            ? _chunker.ChunkWithPages(text)
            : _chunker.ChunkBySections(text);
        if (chunks.Count == 0)
            return Failed("No readable text could be extracted from the PDF.");

        var embeddings = new List<float[]>(chunks.Count);
        foreach (var batch in chunks.Chunk(EmbeddingBatchSize))
        {
            embeddings.AddRange(await _embeddings.EmbedBatchAsync(batch.Select(c => c.Content).ToList(), EmbeddingInputType.Passage));
        }

        // A changed file with the same name becomes the next version; older versions stop being listed.
        var previousVersions = await _db.Documents
            .Where(d => d.UserId == userId && d.FileName == fileName && d.IsActive)
            .ToListAsync(cancellationToken);
        var version = await _db.Documents
            .Where(d => d.UserId == userId && d.FileName == fileName)
            .Select(d => (int?)d.Version).MaxAsync(cancellationToken) is { } max ? max + 1 : 1;
        previousVersions.ForEach(d => d.IsActive = false);

        var document = new UploadedDocument
        {
            UserId = userId,
            FileName = fileName,
            ContentHash = contentHash,
            Version = version,
            DocumentType = "Policy",
            Chunks = chunks.Select((chunk, index) => new DocumentChunk
            {
                ChunkIndex = index + 1,
                Content = chunk.Content,
                SourcePage = chunk.SourcePage ?? "Unknown",
                Embedding = new Pgvector.HalfVector(embeddings[index].Select(v => (Half)v).ToArray()),
                EmbeddingModel = _embeddings.Model
            }).ToList()
        };

        _db.Documents.Add(document);
        await _db.SaveChangesAsync(cancellationToken);

        activity?.SetTag("ingest.chunks", chunks.Count);
        activity?.SetTag("ingest.embedding_batches", (chunks.Count + EmbeddingBatchSize - 1) / EmbeddingBatchSize);
        activity?.SetTag("ingest.redacted", redactedCount);
        return new IngestionOutcome(document, Duplicate: false, previousVersions.Count, redactedCount, null);
    }

    private static IngestionOutcome Failed(string error) => new(null, false, 0, 0, error);
}
