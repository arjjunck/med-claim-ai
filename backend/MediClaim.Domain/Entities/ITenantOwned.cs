namespace MediClaim.Domain.Entities;

/// <summary>
/// Rows protected by Postgres row-level security. OrganisationId is filled in automatically on insert
/// from the signed-in user's organisation, and the database rejects rows for any other organisation.
/// </summary>
public interface ITenantOwned
{
    Guid OrganisationId { get; set; }
}
