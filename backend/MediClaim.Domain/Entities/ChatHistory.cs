namespace MediClaim.Domain.Entities;

public class ChatHistory : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OrganisationId { get; set; }

    public Guid UserId { get; set; }

    public Guid? DocumentId { get; set; }

    public string Question { get; set; } = string.Empty;

    public string Answer { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // What produced the answer, so any answer can be traced and re-evaluated later.
    public List<Guid> RetrievedChunkIds { get; set; } = new();
    public List<Guid> CitedChunkIds { get; set; } = new();
    public string? Model { get; set; }
    public string? EmbeddingModel { get; set; }
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
    public int? LatencyMs { get; set; }
    public double? BestDistance { get; set; }
    public string? TraceId { get; set; }

    // User feedback: 1 = helpful, -1 = not helpful. Thumbs-down answers become evaluation candidates.
    public short? Rating { get; set; }
    public string? FeedbackComment { get; set; }
    public DateTime? FeedbackAt { get; set; }
}