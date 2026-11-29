using Pgvector;

namespace MediClaim.Domain.Entities;

public class DocumentChunk : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OrganisationId { get; set; }

    public Guid DocumentId { get; set; }

    public int ChunkIndex { get; set; }

    public string Content { get; set; } = string.Empty;

    public string? SourcePage { get; set; }

    public HalfVector? Embedding { get; set; }

    public UploadedDocument? Document { get; set; }
}