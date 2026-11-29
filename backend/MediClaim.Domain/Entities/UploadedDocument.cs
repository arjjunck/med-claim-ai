namespace MediClaim.Domain.Entities;

public class UploadedDocument : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OrganisationId { get; set; }

    public Guid UserId { get; set; }

    public string FileName { get; set; } = string.Empty;

    public string DocumentType { get; set; } = "Policy";

    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

    /// <summary>SHA-256 of the uploaded file (hex). Same hash = same file, so it is not processed twice.</summary>
    public string? ContentHash { get; set; }

    /// <summary>1 for the first upload of a file name, +1 for each changed re-upload.</summary>
    public int Version { get; set; } = 1;

    /// <summary>False for versions replaced by a newer upload of the same file name.</summary>
    public bool IsActive { get; set; } = true;

    public List<DocumentChunk> Chunks { get; set; } = new();
}