namespace MediClaim.Domain.Entities;

public class ClaimRecord : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OrganisationId { get; set; }

    public Guid UserId { get; set; }

    public string ClaimNumber { get; set; } = string.Empty;

    public string PatientReference { get; set; } = string.Empty;

    public string ProcedureCode { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    public DateTime ClaimDate { get; set; }

    public string ProviderName { get; set; } = string.Empty;

    /// <summary>Optional free text from the claim, e.g. "after a cycling accident" or "teeth whitening".</summary>
    public string? Description { get; set; }

    public string RiskLevel { get; set; } = "Low";

    public string RiskReason { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}