namespace MediClaim.Domain.Entities;

public static class IngestionStatus
{
    public const string Queued = "Queued";
    public const string Processing = "Processing";
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";
}

/// <summary>A PDF waiting to be (or being) ingested in the background. The table doubles as the queue.</summary>
public class IngestionJob : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OrganisationId { get; set; }

    public Guid UserId { get; set; }

    public string FileName { get; set; } = string.Empty;

    public string Status { get; set; } = IngestionStatus.Queued;

    public int Attempts { get; set; }

    public string? Error { get; set; }

    public Guid? DocumentId { get; set; }

    /// <summary>The uploaded file, cleared once processing finishes. (In production: blob storage.)</summary>
    public byte[]? Content { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;

    public DateTime? StartedAt { get; set; }

    public DateTime? CompletedAt { get; set; }
}
