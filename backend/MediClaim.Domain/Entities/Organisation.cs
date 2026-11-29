namespace MediClaim.Domain.Entities;

/// <summary>A tenant (for example a provider or clinic). All documents, chunks, claims and chats belong to one.</summary>
public class Organisation
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
