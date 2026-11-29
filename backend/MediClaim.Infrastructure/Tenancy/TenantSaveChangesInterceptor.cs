using MediClaim.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace MediClaim.Infrastructure.Tenancy;

/// <summary>
/// Fills OrganisationId on new tenant-owned rows from the current tenant, so controllers cannot forget it.
/// It does not overwrite a value that is already set: a wrong value is rejected by the RLS WITH CHECK
/// policy in the database, which is the real guarantee.
/// </summary>
public sealed class TenantSaveChangesInterceptor(ITenantContext tenant) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Stamp(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Stamp(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Stamp(DbContext? context)
    {
        if (context is null) return;
        foreach (var entry in context.ChangeTracker.Entries<ITenantOwned>().Where(e => e.State == EntityState.Added))
        {
            if (entry.Entity.OrganisationId != Guid.Empty) continue;
            entry.Entity.OrganisationId = tenant.OrganisationId
                ?? throw new InvalidOperationException($"Cannot save {entry.Entity.GetType().Name} without a tenant.");
        }
    }
}
