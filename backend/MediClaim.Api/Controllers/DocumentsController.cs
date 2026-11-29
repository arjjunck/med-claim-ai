using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using MediClaim.Domain.Entities;
using MediClaim.Infrastructure.Data;
using MediClaim.Api.Services;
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
    private readonly DocumentIngestionService _ingestion;
    private readonly IngestionQueue _queue;

    public DocumentsController(MediClaimDbContext db, DocumentIngestionService ingestion, IngestionQueue queue)
    {
        _db = db;
        _ingestion = ingestion;
        _queue = queue;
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

        var outcome = await _ingestion.IngestAsync(userId, file.FileName, buffer.ToArray(), HttpContext.RequestAborted);
        if (outcome.Error is not null)
            return BadRequest(outcome.Error);

        var document = outcome.Document!;
        return Ok(new
        {
            document.Id,
            document.FileName,
            document.UploadedAt,
            ChunkCount = outcome.Duplicate
                ? await _db.DocumentChunks.CountAsync(c => c.DocumentId == document.Id)
                : document.Chunks.Count,
            document.Version,
            outcome.Duplicate,
            outcome.ReplacedVersions,
            outcome.RedactedCount,
            Preview = document.Chunks.OrderBy(c => c.ChunkIndex).FirstOrDefault()?.Content
        });
    }

    /// <summary>
    /// Queues a PDF for background ingestion and returns immediately with a job id. Poll
    /// GET /api/documents/jobs/{jobId} for the status; large PDFs should use this instead of /upload.
    /// </summary>
    [HttpPost("upload-async")]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    public async Task<IActionResult> UploadAsync(IFormFile file)
    {
        if (file.Length == 0)
            return BadRequest("Uploaded file is empty.");
        if (!file.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            return BadRequest("Only PDF files are supported.");

        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userIdValue))
            return Unauthorized("User ID was not found in token.");

        await using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        var job = new MediClaim.Domain.Entities.IngestionJob
        {
            UserId = Guid.Parse(userIdValue),
            FileName = file.FileName,
            Content = buffer.ToArray()
        };
        _db.IngestionJobs.Add(job);
        await _db.SaveChangesAsync();
        _queue.Signal();

        return AcceptedAtAction(nameof(GetJob), new { jobId = job.Id }, new { JobId = job.Id, job.Status });
    }

    [HttpGet("jobs/{jobId:guid}")]
    public async Task<IActionResult> GetJob(Guid jobId)
    {
        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userIdValue))
            return Unauthorized("User ID was not found in token.");
        var userId = Guid.Parse(userIdValue);

        var job = await _db.IngestionJobs
            .Where(j => j.Id == jobId && j.UserId == userId)
            .Select(j => new { j.Id, j.FileName, j.Status, j.Attempts, j.Error, j.DocumentId, j.CreatedAt, j.CompletedAt })
            .FirstOrDefaultAsync();
        return job is null ? NotFound("Job not found.") : Ok(job);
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
