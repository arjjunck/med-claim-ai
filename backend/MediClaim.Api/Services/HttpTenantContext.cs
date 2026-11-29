using MediClaim.Application.Security;
using MediClaim.Infrastructure.Tenancy;

namespace MediClaim.Api.Services;

/// <summary>
/// Tenant = the organisation in the signed-in user's token (claim "org_id"), unless a background job
/// has set one explicitly with <see cref="Override"/> for its own scope.
/// </summary>
public sealed class HttpTenantContext(IHttpContextAccessor accessor) : ITenantContext
{
    private Guid? _override;

    public Guid? OrganisationId => _override ??
        (Guid.TryParse(accessor.HttpContext?.User.FindFirst(JwtTokenService.OrganisationClaim)?.Value, out var id) ? id : null);

    public void Override(Guid organisationId) => _override = organisationId;
}
