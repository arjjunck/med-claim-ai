namespace MediClaim.Domain.Entities;

/// <summary>
/// One compliance-agent review of a claim. Written by the NestJS compliance-agent service; the schema is
/// owned here so there is one migration history. The agent can only flag or report no issues; a human
/// accepts or overrides (HumanDecision). It can never approve a claim.
/// </summary>
public class AgentRun : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganisationId { get; set; }
    public Guid UserId { get; set; }
    public Guid ClaimId { get; set; }
    public Guid? PolicyDocumentId { get; set; }
    public string Status { get; set; } = "running";        // running | completed | failed
    public string? Verdict { get; set; }                    // flagged | no_issues
    public string? Summary { get; set; }
    public string Reasons { get; set; } = "[]";             // jsonb
    public string Citations { get; set; } = "[]";           // jsonb
    public int Steps { get; set; }
    public string? Model { get; set; }
    public string? Error { get; set; }
    public string? HumanDecision { get; set; }              // accepted | overridden
    public string? HumanNote { get; set; }
    public DateTime? DecidedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}

/// <summary>Audit trail: every tool call the agent made, with validated input and output.</summary>
public class AgentToolCall : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganisationId { get; set; }
    public Guid RunId { get; set; }
    public int Step { get; set; }
    public string Tool { get; set; } = string.Empty;
    public string Input { get; set; } = "{}";               // jsonb
    public string? Output { get; set; }                     // jsonb
    public string? Error { get; set; }
    public int DurationMs { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
