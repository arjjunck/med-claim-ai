namespace MediClaim.Infrastructure.Tenancy;

/// <summary>The organisation the current request acts for, or null (for example before sign-in).</summary>
public interface ITenantContext
{
    Guid? OrganisationId { get; }
}

/// <summary>Fixed tenant, for tests, background jobs and tools.</summary>
public sealed class FixedTenantContext(Guid? organisationId) : ITenantContext
{
    public Guid? OrganisationId { get; } = organisationId;
}
