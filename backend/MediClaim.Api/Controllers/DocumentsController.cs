using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using MediClaim.Application.Chat;
using MediClaim.Application.Documents;
using MediClaim.Application.Privacy;
using MediClaim.Domain.Entities;
using MediClaim.Infrastructure.Data;
using MediClaim.Infrastructure.Documents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MediClaim.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class DocumentsController : ControllerBase
{
    private readonly MediClaimDbContext _db;
    private readonly PdfTextExtractor _pdfTextExtractor;
    private readonly TextChunker _textChunker;
    private readonly EmbeddingService _embeddingService;
    private readonly IConfiguration _configuration;

    public DocumentsController(
        MediClaimDbContext db,
        PdfTextExtractor pdfTextExtractor,
        TextChunker textChunker,
        EmbeddingService embeddingService,
        IConfiguration configuration)
    {
        _db = db;
        _pdfTextExtractor = pdfTextExtractor;
        _textChunker = textChunker;
        _embeddingService = embeddingService;
        _configuration = configuration;
    }

    [HttpPost("upload")]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    public async Task<IActionResult> Upload(IFormFile file)
    {
        if (file.Length == 0)
            return BadRequest("Uploaded file is empty.");

        if (!file.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            return BadRequest("Only PDF files are supported.");

        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userIdValue))
            return Unauthorized("User ID was not found in token.");

        var userId = Guid.Parse(userIdValue);

        await using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        var contentHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(buffer.ToArray())).ToLowerInvariant();

        // Same file already uploaded (and still active): return it instead of extracting and embedding again.
        var existing = await _db.Documents
            .Where(d => d.UserId == userId && d.ContentHash == contentHash && d.IsActive)
            .Select(d => new { d.Id, d.FileName, d.UploadedAt, d.Version, ChunkCount = d.Chunks.Count })
            .FirstOrDefaultAsync();
        if (existing is not null)
            return Ok(new { existing.Id, existing.FileName, existing.UploadedAt, existing.ChunkCount, existing.Version, Duplicate = true, RedactedCount = 0, Preview = (string?)null });

        buffer.Position = 0;
        var extractedText = _pdfTextExtractor.ExtractText(buffer);

        if (string.IsNullOrWhiteSpace(extractedText))
            return BadRequest("No readable text could be extracted from the PDF.");

        // Redact personal data before anything is chunked, embedded (sent to NVIDIA) or stored.
        var redactedCount = 0;
        if (_configuration.GetValue("Privacy:RedactPii", true))
        {
            var redaction = PiiRedactor.Redact(extractedText);
            extractedText = redaction.Text;
            redactedCount = redaction.Total;
            if (redactedCount > 0)
                HttpContext.RequestServices.GetRequiredService<ILogger<DocumentsController>>().LogInformation(
                    "Redacted {Count} personal data items from upload ({Kinds})",
                    redactedCount, string.Join(", ", redaction.Counts.Select(kv => $"{kv.Key}={kv.Value}")));
        }

        // "sections" (default): one chunk per numbered section. "fixed": 220-word windows, 40 overlap.
        var chunks = _configuration["Chunking:Strategy"] == "fixed"
            ? _textChunker.ChunkWithPages(extractedText)
            : _textChunker.ChunkBySections(extractedText);

        // Page markers alone (e.g. a scanned PDF) produce no chunks
        if (chunks.Count == 0)
            return BadRequest("No readable text could be extracted from the PDF.");

        // Generate embeddings for all chunks in one batch call
        var embeddings = await _embeddingService.EmbedBatchAsync(chunks.Select(c => c.Content).ToList(), EmbeddingInputType.Passage);

        // A changed file with the same name becomes the next version; older versions stop being listed.
        var previousVersions = await _db.Documents
            .Where(d => d.UserId == userId && d.FileName == file.FileName && d.IsActive)
            .ToListAsync();
        var version = await _db.Documents
            .Where(d => d.UserId == userId && d.FileName == file.FileName)
            .Select(d => (int?)d.Version).MaxAsync() is { } max ? max + 1 : 1;
        previousVersions.ForEach(d => d.IsActive = false);

        var document = new UploadedDocument
        {
            UserId = userId,
            FileName = file.FileName,
            ContentHash = contentHash,
            Version = version,
            DocumentType = "Policy",
            Chunks = chunks.Select((chunk, index) => new DocumentChunk
            {
                ChunkIndex = index + 1,
                Content = chunk.Content,
                SourcePage = chunk.SourcePage ?? "Unknown",
                Embedding = new Pgvector.HalfVector(embeddings[index].Select(v => (Half)v).ToArray()),
                EmbeddingModel = _embeddingService.Model
            }).ToList()
        };

        _db.Documents.Add(document);
        await _db.SaveChangesAsync();

        return Ok(new
        {
            document.Id,
            document.FileName,
            document.UploadedAt,
            ChunkCount = document.Chunks.Count,
            document.Version,
            Duplicate = false,
            ReplacedVersions = previousVersions.Count,
            RedactedCount = redactedCount,
            Preview = document.Chunks.FirstOrDefault()?.Content
        });
    }

    /// <summary>
    /// Deletes a document, its chunks (cascade) and its chat history. Removing the chunks is what stops the
    /// content being retrieved again (right to erasure, and freshness when a policy is withdrawn).
    /// </summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> DeleteDocument(Guid id)
    {
        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userIdValue))
            return Unauthorized("User ID was not found in token.");
        var userId = Guid.Parse(userIdValue);

        var document = await _db.Documents.FirstOrDefaultAsync(d => d.Id == id && d.UserId == userId);
        if (document is null)
            return NotFound("Document not found.");

        await using var transaction = await _db.Database.BeginTransactionAsync();
        await _db.ChatHistory.Where(c => c.DocumentId == id).ExecuteDeleteAsync();
        _db.Documents.Remove(document);

        // Deleting the current version brings back the newest remaining one, so the file does not vanish.
        if (document.IsActive)
        {
            var previous = await _db.Documents
                .Where(d => d.UserId == userId && d.FileName == document.FileName && d.Id != id)
                .OrderByDescending(d => d.Version)
                .FirstOrDefaultAsync();
            if (previous is not null)
                previous.IsActive = true;
        }

        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        return NoContent();
    }

    [HttpGet]
    public async Task<IActionResult> GetMyDocuments([FromQuery] bool includeInactive = false)
    {
        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userIdValue))
            return Unauthorized("User ID was not found in token.");

        var userId = Guid.Parse(userIdValue);

        var documents = await _db.Documents
            .Where(document => document.UserId == userId && (includeInactive || document.IsActive))
            .OrderByDescending(document => document.UploadedAt)
            .Select(document => new
            {
                document.Id,
                document.FileName,
                document.DocumentType,
                document.UploadedAt,
                document.Version,
                document.IsActive,
                ChunkCount = document.Chunks.Count
            })
            .ToListAsync();

        return Ok(documents);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetDocumentById(Guid id)
    {
        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userIdValue))
            return Unauthorized("User ID was not found in token.");

        var userId = Guid.Parse(userIdValue);

        var document = await _db.Documents
            .Where(document => document.Id == id && document.UserId == userId)
            .Select(document => new
            {
                document.Id,
                document.FileName,
                document.DocumentType,
                document.UploadedAt,
                ChunkCount = document.Chunks.Count,
                Chunks = document.Chunks
                    .OrderBy(chunk => chunk.ChunkIndex)
                    .Take(5)
                    .Select(chunk => new
                    {
                        chunk.Id,
                        chunk.ChunkIndex,
                        chunk.SourcePage,
                        chunk.Content
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync();

        if (document is null)
            return NotFound("Document not found.");

        return Ok(document);
    }
}
