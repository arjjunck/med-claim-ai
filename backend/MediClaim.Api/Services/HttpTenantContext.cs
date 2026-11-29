using MediClaim.Application.Security;
using MediClaim.Infrastructure.Tenancy;

namespace MediClaim.Api.Services;

/// <summary>Tenant = the organisation in the signed-in user's token (claim "org_id").</summary>
public sealed class HttpTenantContext(IHttpContextAccessor accessor) : ITenantContext
{
    public Guid? OrganisationId =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirst(JwtTokenService.OrganisationClaim)?.Value, out var id) ? id : null;
}
