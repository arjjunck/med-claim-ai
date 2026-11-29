using Microsoft.AspNetCore.RateLimiting;
using System.Diagnostics;
using System.Security.Claims;
using MediClaim.Api.Contracts.Chat;
using MediClaim.Application.Chat;
using MediClaim.Application.Privacy;
using MediClaim.Domain.Entities;
using MediClaim.Infrastructure.Data;
using MediClaim.Api.Services;
using MediClaim.Infrastructure.Search;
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
    private readonly string _embeddingModel;

    public ChatController(
        MediClaimDbContext db,
        AiAnswerService aiAnswerService,
        RetrievalPipeline retrieval,
        ILogger<ChatController> logger,
        IConfiguration configuration,
        EmbeddingService embeddingService)
    {
        _db = db;
        _aiAnswerService = aiAnswerService;
        _retrieval = retrieval;
        _logger = logger;
        _redactPii = configuration.GetValue("Privacy:RedactPii", true);
        _embeddingModel = embeddingService.Model;
    }

    private const string AbstainAnswer = "I could not find enough relevant information in this document to answer the question.";

    [HttpPost("ask")]
    [EnableRateLimiting(RateLimitPolicies.Ai)]
    public async Task<ActionResult<AskQuestionResponse>> Ask(AskQuestionRequest request)
    {
        var started = Stopwatch.GetTimestamp();
        var (error, prepared) = await PrepareAsync(request);
        if (error is not null)
            return error;
        if (prepared!.UserMessage is null)
            return Ok(new AskQuestionResponse(AbstainAnswer, new List<SourceChunkResponse>()));

        AnswerResult answer;
        using (var activity = StartGenerateActivity())
        {
            try
            {
                answer = await _aiAnswerService.GenerateAnswerAsync(prepared.UserMessage);
            }
            catch (HttpRequestException ex)
            {
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                _logger.LogError(ex, "AI answer generation failed.");
                return StatusCode(StatusCodes.Status502BadGateway, "The AI service is currently unavailable. Please try again later.");
            }
            TagUsage(activity, answer);
        }

        return Ok(await CompleteAsync(prepared, answer, started));
    }

    /// <summary>
    /// Same as /ask, streamed as server-sent events so the first words appear quickly:
    ///   event: sources  (retrieved chunks, before generation)
    ///   event: delta    (answer text as it is generated)
    ///   event: done     (final answer with citations validated, cited sources and chatId)
    ///   event: error
    /// The final answer can differ slightly from the streamed text: invalid citation labels are removed.
    /// </summary>
    [HttpPost("ask/stream")]
    [EnableRateLimiting(RateLimitPolicies.Ai)]
    public async Task AskStream(AskQuestionRequest request)
    {
        var started = Stopwatch.GetTimestamp();
        var (error, prepared) = await PrepareAsync(request);
        if (error is not null)
        {
            await error.ExecuteResultAsync(ControllerContext);
            return;
        }

        Response.Headers.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no"; // nginx: do not buffer the stream
        var cancellationToken = HttpContext.RequestAborted;

        if (prepared!.UserMessage is null)
        {
            await SendEventAsync("done", new AskQuestionResponse(AbstainAnswer, new List<SourceChunkResponse>()), cancellationToken);
            return;
        }

        await SendEventAsync("sources", prepared.Chunks.Select((c, i) => new { Label = Citations.Label(i + 1), c.SourcePage, c.ChunkIndex }), cancellationToken);

        var text = new System.Text.StringBuilder();
        AnswerResult? usage = null;
        using (var activity = StartGenerateActivity())
        {
            activity?.SetTag("gen_ai.response.streamed", true);
            try
            {
                await foreach (var piece in _aiAnswerService.StreamAnswerAsync(prepared.UserMessage, cancellationToken))
                {
                    if (piece.Delta is not null)
                    {
                        text.Append(piece.Delta);
                        await SendEventAsync("delta", new { Text = piece.Delta }, cancellationToken);
                    }
                    usage = piece.Final ?? usage;
                }
            }
            catch (HttpRequestException ex)
            {
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                _logger.LogError(ex, "AI answer streaming failed.");
                await SendEventAsync("error", new { Message = "The AI service is currently unavailable. Please try again later." }, cancellationToken);
                return;
            }
            usage = (usage ?? new AnswerResult("", "", null, null)) with { Text = text.Length > 0 ? text.ToString().Trim() : "I could not generate an answer from the document context." };
            TagUsage(activity, usage);
        }

        await SendEventAsync("done", await CompleteAsync(prepared, usage, started), CancellationToken.None);
    }

    [HttpPost("{chatId:guid}/feedback")]
    public async Task<IActionResult> Feedback(Guid chatId, FeedbackRequest request)
    {
        short? rating = request.Rating?.ToLowerInvariant() switch { "up" => 1, "down" => -1, _ => null };
        if (rating is null)
            return BadRequest("Rating must be \"up\" or \"down\".");

        var userId = GetCurrentUserId();
        var chat = await _db.ChatHistory.FirstOrDefaultAsync(c => c.Id == chatId && c.UserId == userId);
        if (chat is null)
            return NotFound("Chat message not found.");

        chat.Rating = rating;
        chat.FeedbackComment = string.IsNullOrWhiteSpace(request.Comment) ? null : PiiRedactor.Redact(request.Comment.Trim()).Text;
        chat.FeedbackAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>
    /// Thumbs-down answers with what produced them, for turning into evaluation questions
    /// (see evals/README.md, "Feedback loop").
    /// </summary>
    [HttpGet("feedback/negative")]
    public async Task<IActionResult> NegativeFeedback()
    {
        var userId = GetCurrentUserId();
        var items = await _db.ChatHistory
            .Where(c => c.UserId == userId && c.Rating == -1)
            .OrderByDescending(c => c.FeedbackAt)
            .Select(c => new
            {
                ChatId = c.Id,
                c.DocumentId,
                c.Question,
                c.Answer,
                c.FeedbackComment,
                c.CitedChunkIds,
                CitedPages = _db.DocumentChunks.Where(ch => c.CitedChunkIds.Contains(ch.Id)).Select(ch => ch.SourcePage).ToList(),
                c.Model,
                c.TraceId,
                c.FeedbackAt
            })
            .ToListAsync();
        return Ok(items);
    }

    private sealed record Prepared(Guid UserId, Guid DocumentId, string Question, RetrievalResult Retrieval, string? UserMessage)
    {
        public List<ScoredChunk> Chunks => Retrieval.Chunks;
    }

    /// <summary>Validate, redact, retrieve and build the prompt. UserMessage is null when the app abstains.</summary>
    private async Task<(ActionResult? Error, Prepared? Prepared)> PrepareAsync(AskQuestionRequest request)
    {
        var userId = GetCurrentUserId();
        if (string.IsNullOrWhiteSpace(request.Question))
            return (BadRequest("Question cannot be empty."), null);

        var documentExists = await _db.Documents.AnyAsync(d => d.Id == request.DocumentId && d.UserId == userId);
        if (!documentExists)
            return (NotFound("Document not found."), null);

        // The question is redacted before it is embedded, sent to the LLM or stored in chat history.
        var question = _redactPii ? PiiRedactor.Redact(request.Question).Text : request.Question;
        var retrieval = await _retrieval.RetrieveAsync(question, request.DocumentId, HttpContext.RequestAborted);

        if (retrieval.Chunks.Count == 0)
        {
            _logger.LogInformation("Ask abstained: best distance {BestDistance:F4}, {Candidates} candidates, none relevant",
                retrieval.BestDistance, retrieval.CandidateCount);
            return (null, new Prepared(userId, request.DocumentId, question, retrieval, null));
        }

        var userMessage = PromptBuilder.BuildUserMessage(question, retrieval.Chunks.Select((chunk, i) =>
            new ContextChunk(Citations.Label(i + 1), chunk.SourcePage, chunk.Content)));
        return (null, new Prepared(userId, request.DocumentId, question, retrieval, userMessage));
    }

    /// <summary>Validate citations, store the turn with everything that produced it, build the response.</summary>
    private async Task<AskQuestionResponse> CompleteAsync(Prepared prepared, AnswerResult answer, long started)
    {
        var chunks = prepared.Chunks;
        var citations = Citations.Validate(answer.Text, chunks.Count);
        if (citations.InvalidLabels.Count > 0)
            _logger.LogWarning("Answer cited labels not in the context: {Labels}", string.Join(", ", citations.InvalidLabels));

        var latencyMs = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var chat = new ChatHistory
        {
            UserId = prepared.UserId,
            DocumentId = prepared.DocumentId,
            Question = prepared.Question,
            Answer = citations.Answer,
            RetrievedChunkIds = chunks.Select(c => c.Id).ToList(),
            CitedChunkIds = citations.CitedPositions.Select(p => chunks[p - 1].Id).ToList(),
            Model = answer.Model,
            EmbeddingModel = _embeddingModel,
            InputTokens = answer.InputTokens,
            OutputTokens = answer.OutputTokens,
            LatencyMs = latencyMs,
            BestDistance = double.IsNaN(prepared.Retrieval.BestDistance) ? null : prepared.Retrieval.BestDistance,
            TraceId = Activity.Current?.TraceId.ToString()
        };
        _db.ChatHistory.Add(chat);
        await _db.SaveChangesAsync();

        _logger.LogInformation(
            "Ask timing: embed={EmbedMs:F1}ms search={SearchMs:F1}ms rerank={RerankMs:F1}ms total={TotalMs}ms matched={MatchedCount} candidates={Candidates} reranked={Reranked} best={BestDistance:F4} tokens={InputTokens}/{OutputTokens}",
            prepared.Retrieval.EmbedMs, prepared.Retrieval.SearchMs, prepared.Retrieval.RerankMs, latencyMs, chunks.Count,
            prepared.Retrieval.CandidateCount, prepared.Retrieval.Reranked, prepared.Retrieval.BestDistance, answer.InputTokens, answer.OutputTokens);

        // Show the chunks the answer cites; if it cites none, show everything it was given.
        var positions = citations.CitedPositions.Count > 0 ? citations.CitedPositions : Enumerable.Range(1, chunks.Count).ToList();
        var sources = positions
            .Select(position => (Position: position, Chunk: chunks[position - 1]))
            .Select(x => new SourceChunkResponse(
                x.Chunk.Id,
                x.Chunk.ChunkIndex,
                x.Chunk.SourcePage,
                x.Chunk.Content.Length > 600 ? x.Chunk.Content[..600] + "..." : x.Chunk.Content,
                Citations.Label(x.Position),
                citations.CitedPositions.Count > 0))
            .ToList();

        return new AskQuestionResponse(citations.Answer, sources, chat.Id);
    }

    private Activity? StartGenerateActivity()
    {
        var activity = RagTelemetry.Source.StartActivity("rag.generate");
        activity?.SetTag("gen_ai.operation.name", "chat");
        activity?.SetTag("gen_ai.system", "nvidia_nim");
        return activity;
    }

    private static void TagUsage(Activity? activity, AnswerResult answer)
    {
        activity?.SetTag("gen_ai.request.model", answer.Model);
        activity?.SetTag("gen_ai.usage.input_tokens", answer.InputTokens);
        activity?.SetTag("gen_ai.usage.output_tokens", answer.OutputTokens);
    }

    private async Task SendEventAsync(string name, object data, CancellationToken cancellationToken)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(data, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        await Response.WriteAsync($"event: {name}\ndata: {json}\n\n", cancellationToken);
        await Response.Body.FlushAsync(cancellationToken);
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
