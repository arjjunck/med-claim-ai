using System.Security.Claims;
using MediClaim.Api.Services;
using MediClaim.Application.Chat;
using MediClaim.Application.Privacy;
using MediClaim.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace MediClaim.Api.Controllers;

public record SearchRequest(Guid DocumentId, string Query);

public record SearchHit(string Label, Guid ChunkId, int ChunkIndex, string? SourcePage, string Content, double Distance, double Score);

/// <summary>
/// Retrieval only (no answer generation): the same pipeline as chat (hybrid search, relevance threshold,
/// reranking). Used by the compliance agent's search_policy tool so it reuses this RAG instead of
/// re-implementing it. An empty list means nothing relevant was found.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class SearchController(MediClaimDbContext db, RetrievalPipeline retrieval) : ControllerBase
{
    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.Ai)]
    public async Task<ActionResult<List<SearchHit>>> Search(SearchRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
            return BadRequest("Query cannot be empty.");

        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        if (!await db.Documents.AnyAsync(d => d.Id == request.DocumentId && d.UserId == userId))
            return NotFound("Document not found.");

        var result = await retrieval.RetrieveAsync(PiiRedactor.Redact(request.Query).Text, request.DocumentId, HttpContext.RequestAborted);
        return Ok(result.Chunks.Select((c, i) => new SearchHit(
            Citations.Label(i + 1), c.Id, c.ChunkIndex, c.SourcePage, c.Content, c.Distance, c.Score)).ToList());
    }
}
