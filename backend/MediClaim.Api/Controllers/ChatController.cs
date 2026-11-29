using Microsoft.AspNetCore.RateLimiting;
using System.Diagnostics;
using System.Security.Claims;
using MediClaim.Api.Contracts.Chat;
using MediClaim.Application.Chat;
using MediClaim.Domain.Entities;
using MediClaim.Infrastructure.Data;
using MediClaim.Infrastructure.Search;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MediClaim.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ChatController : ControllerBase
{
    private readonly MediClaimDbContext _db;
    private readonly SimpleChunkSearchService _chunkSearchService;
    private readonly AiAnswerService _aiAnswerService;
    private readonly EmbeddingService _embeddingService;
    private readonly VectorSearchService _vectorSearchService;
    private readonly ILogger<ChatController> _logger;
    private readonly RetrievalOptions _retrieval;

    public ChatController(
        MediClaimDbContext db,
        SimpleChunkSearchService chunkSearchService,
        AiAnswerService aiAnswerService,
        EmbeddingService embeddingService,
        VectorSearchService vectorSearchService,
        ILogger<ChatController> logger,
        IOptions<RetrievalOptions> retrievalOptions)
    {
        _db = db;
        _chunkSearchService = chunkSearchService;
        _aiAnswerService = aiAnswerService;
        _embeddingService = embeddingService;
        _vectorSearchService = vectorSearchService;
        _logger = logger;
        _retrieval = retrievalOptions.Value;
    }

    [HttpPost("ask")]
    [EnableRateLimiting(RateLimitPolicies.Ai)]
    public async Task<ActionResult<AskQuestionResponse>> Ask(AskQuestionRequest request)
    {
        var userId = GetCurrentUserId();
        double loadMs, embedMs = 0, searchMs = 0, generateMs;
        var started = Stopwatch.GetTimestamp();

        var document = await _db.Documents
            .AsNoTracking()
            .Where(document => document.Id == request.DocumentId && document.UserId == userId)
            .Select(document => new { document.Id })
            .FirstOrDefaultAsync();

        if (document is null)
        {
            return NotFound("Document not found.");
        }

        var hasEmbeddings = await _db.DocumentChunks
            .AnyAsync(chunk => chunk.DocumentId == document.Id && chunk.Embedding != null);
        loadMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        if (string.IsNullOrWhiteSpace(request.Question))
            return BadRequest("Question cannot be empty.");

        List<ScoredChunk> matchedChunks;

        // Use vector search if embeddings exist, otherwise fall back to keyword
        if (hasEmbeddings)
        {
            try
            {
                var embedStarted = Stopwatch.GetTimestamp();
                var queryEmbedding = await _embeddingService.EmbedAsync(request.Question, EmbeddingInputType.Query);
                embedMs = Stopwatch.GetElapsedTime(embedStarted).TotalMilliseconds;

                var searchStarted = Stopwatch.GetTimestamp();
                matchedChunks = await _vectorSearchService.SearchAsync(queryEmbedding, document.Id, _retrieval.TopK);
                searchMs = Stopwatch.GetElapsedTime(searchStarted).TotalMilliseconds;
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "Embedding request failed; falling back to keyword search.");
                matchedChunks = await KeywordSearchAsync(request.Question, document.Id);
            }
        }
        else
        {
            matchedChunks = await KeywordSearchAsync(request.Question, document.Id);
        }

        var bestDistance = matchedChunks.Count > 0 ? matchedChunks.Min(c => c.Distance) : double.NaN;
        var retrievedCount = matchedChunks.Count;
        matchedChunks = RelevanceFilter.Apply(matchedChunks, _retrieval.MaxCosineDistance);

        if (matchedChunks.Count == 0)
        {
            _logger.LogInformation(
                "Ask abstained: best distance {BestDistance:F4} above threshold {Threshold} ({Retrieved} retrieved)",
                bestDistance, _retrieval.MaxCosineDistance, retrievedCount);
            return Ok(new AskQuestionResponse(
                "I could not find enough relevant information in this document to answer the question.",
                new List<SourceChunkResponse>()
            ));
        }

        var context = string.Join("\n\n", matchedChunks.Select(chunk =>
            $"Chunk {chunk.ChunkIndex}: {chunk.Content}"));

        string answer;
        var generateStarted = Stopwatch.GetTimestamp();
        try
        {
            answer = await _aiAnswerService.GenerateAnswerAsync(request.Question, context);
            generateMs = Stopwatch.GetElapsedTime(generateStarted).TotalMilliseconds;
            _logger.LogInformation(
                "Ask timing: load={LoadMs:F1}ms embed={EmbedMs:F1}ms search={SearchMs:F1}ms generate={GenerateMs:F1}ms matched={MatchedCount} best={BestDistance:F4}",
                loadMs, embedMs, searchMs, generateMs, matchedChunks.Count, bestDistance);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "AI answer generation failed.");
            return StatusCode(StatusCodes.Status502BadGateway,
                "The AI service is currently unavailable. Please try again later.");
        }

        var chatHistory = new ChatHistory
        {
            UserId = userId,
            DocumentId = document.Id,
            Question = request.Question,
            Answer = answer
        };

        _db.ChatHistory.Add(chatHistory);
        await _db.SaveChangesAsync();

        var sources = matchedChunks
            .Select(chunk => new SourceChunkResponse(
                chunk.Id,
                chunk.ChunkIndex,
                chunk.SourcePage,
                chunk.Content.Length > 600
                    ? chunk.Content[..600] + "..."
                    : chunk.Content
            ))
            .ToList();

        return Ok(new AskQuestionResponse(answer, sources));
    }

    private async Task<List<ScoredChunk>> KeywordSearchAsync(string question, Guid documentId)
    {
        // Keyword fallback has no similarity score, so Distance is NaN.
        var chunks = await _db.DocumentChunks
            .AsNoTracking()
            .Where(chunk => chunk.DocumentId == documentId)
            .Select(chunk => new DocumentChunk
            {
                Id = chunk.Id,
                ChunkIndex = chunk.ChunkIndex,
                SourcePage = chunk.SourcePage,
                Content = chunk.Content
            })
            .ToListAsync();

        return _chunkSearchService.Search(question, chunks)
            .Select(chunk => new ScoredChunk(chunk.Id, chunk.ChunkIndex, chunk.SourcePage, chunk.Content, double.NaN))
            .ToList();
    }

    private Guid GetCurrentUserId()
    {
        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userIdValue))
            throw new UnauthorizedAccessException("User ID was not found in token.");
        return Guid.Parse(userIdValue);
    }

    [HttpGet("history/{documentId:guid}")]
    public async Task<ActionResult<List<ChatHistoryResponse>>> GetHistory(Guid documentId)
    {
        var userId = GetCurrentUserId();

        var documentExists = await _db.Documents.AnyAsync(document =>
            document.Id == documentId && document.UserId == userId);

        if (!documentExists)
            return NotFound("Document not found.");

        var history = await _db.ChatHistory
            .Where(chat => chat.UserId == userId && chat.DocumentId == documentId)
            .OrderBy(chat => chat.CreatedAt)
            .Select(chat => new ChatHistoryResponse(
                chat.Id,
                documentId,
                chat.Question,
                chat.Answer,
                chat.CreatedAt
            ))
            .ToListAsync();

        return Ok(history);
    }
}
