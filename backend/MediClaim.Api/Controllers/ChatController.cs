using Microsoft.AspNetCore.RateLimiting;
using System.Diagnostics;
using System.Security.Claims;
using MediClaim.Api.Contracts.Chat;
using MediClaim.Application.Chat;
using MediClaim.Application.Privacy;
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
public class ChatController : ControllerBase
{
    private readonly MediClaimDbContext _db;
    private readonly AiAnswerService _aiAnswerService;
    private readonly RetrievalPipeline _retrieval;
    private readonly ILogger<ChatController> _logger;
    private readonly bool _redactPii;

    public ChatController(
        MediClaimDbContext db,
        AiAnswerService aiAnswerService,
        RetrievalPipeline retrieval,
        ILogger<ChatController> logger,
        IConfiguration configuration)
    {
        _db = db;
        _aiAnswerService = aiAnswerService;
        _retrieval = retrieval;
        _logger = logger;
        _redactPii = configuration.GetValue("Privacy:RedactPii", true);
    }

    [HttpPost("ask")]
    [EnableRateLimiting(RateLimitPolicies.Ai)]
    public async Task<ActionResult<AskQuestionResponse>> Ask(AskQuestionRequest request)
    {
        var userId = GetCurrentUserId();
        var started = Stopwatch.GetTimestamp();

        if (string.IsNullOrWhiteSpace(request.Question))
            return BadRequest("Question cannot be empty.");

        var documentExists = await _db.Documents
            .AnyAsync(document => document.Id == request.DocumentId && document.UserId == userId);
        if (!documentExists)
            return NotFound("Document not found.");
        var loadMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        // The question is redacted before it is embedded, sent to the LLM or stored in chat history.
        var question = _redactPii ? PiiRedactor.Redact(request.Question).Text : request.Question;

        var retrieval = await _retrieval.RetrieveAsync(question, request.DocumentId, HttpContext.RequestAborted);
        var matchedChunks = retrieval.Chunks;

        if (matchedChunks.Count == 0)
        {
            _logger.LogInformation(
                "Ask abstained: best distance {BestDistance:F4}, {Candidates} candidates, none relevant",
                retrieval.BestDistance, retrieval.CandidateCount);
            return Ok(new AskQuestionResponse(
                "I could not find enough relevant information in this document to answer the question.",
                new List<SourceChunkResponse>()
            ));
        }

        var userMessage = PromptBuilder.BuildUserMessage(question, matchedChunks.Select((chunk, i) =>
            new ContextChunk(Citations.Label(i + 1), chunk.SourcePage, chunk.Content)));

        string answer;
        double generateMs;
        var generateStarted = Stopwatch.GetTimestamp();
        try
        {
            answer = await _aiAnswerService.GenerateAnswerAsync(userMessage);
            generateMs = Stopwatch.GetElapsedTime(generateStarted).TotalMilliseconds;
            _logger.LogInformation(
                "Ask timing: load={LoadMs:F1}ms embed={EmbedMs:F1}ms search={SearchMs:F1}ms rerank={RerankMs:F1}ms generate={GenerateMs:F1}ms matched={MatchedCount} candidates={Candidates} reranked={Reranked} best={BestDistance:F4}",
                loadMs, retrieval.EmbedMs, retrieval.SearchMs, retrieval.RerankMs, generateMs, matchedChunks.Count,
                retrieval.CandidateCount, retrieval.Reranked, retrieval.BestDistance);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "AI answer generation failed.");
            return StatusCode(StatusCodes.Status502BadGateway,
                "The AI service is currently unavailable. Please try again later.");
        }

        var citations = Citations.Validate(answer, matchedChunks.Count);
        if (citations.InvalidLabels.Count > 0)
            _logger.LogWarning("Answer cited labels not in the context: {Labels}", string.Join(", ", citations.InvalidLabels));

        var chatHistory = new ChatHistory
        {
            UserId = userId,
            DocumentId = request.DocumentId,
            Question = question,
            Answer = citations.Answer
        };

        _db.ChatHistory.Add(chatHistory);
        await _db.SaveChangesAsync();

        // Show the chunks the answer cites; if it cites none, show everything it was given.
        var positions = citations.CitedPositions.Count > 0
            ? citations.CitedPositions
            : Enumerable.Range(1, matchedChunks.Count).ToList();
        var sources = positions
            .Select(position => (Position: position, Chunk: matchedChunks[position - 1]))
            .Select(x => new SourceChunkResponse(
                x.Chunk.Id,
                x.Chunk.ChunkIndex,
                x.Chunk.SourcePage,
                x.Chunk.Content.Length > 600
                    ? x.Chunk.Content[..600] + "..."
                    : x.Chunk.Content,
                Citations.Label(x.Position),
                citations.CitedPositions.Count > 0
            ))
            .ToList();

        return Ok(new AskQuestionResponse(citations.Answer, sources));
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
