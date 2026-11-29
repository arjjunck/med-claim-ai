using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace MediClaim.Infrastructure.Tenancy;

/// <summary>
/// Runs on every connection EF opens:
///   SET ROLE mediclaim_tenant                          -- a role that does NOT bypass row-level security
///   SELECT set_config('app.current_tenant', '...')    -- read by the RLS policies
/// Superusers and table owners skip RLS (owners only without FORCE), so switching role is what makes the
/// policies apply. With no tenant the setting is empty and the policies match no rows (default deny).
/// Npgsql resets session state (DISCARD ALL) when a connection goes back to the pool, so a tenant never
/// leaks into the next request that reuses the connection.
/// </summary>
public sealed class TenantConnectionInterceptor(ITenantContext tenant) : DbConnectionInterceptor
{
    public const string TenantRole = "mediclaim_tenant";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = CreateCommand(connection);
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var command = CreateCommand(connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private DbCommand CreateCommand(DbConnection connection)
    {
        var command = connection.CreateCommand();
        command.CommandText = $"SET ROLE {TenantRole}; SELECT set_config('app.current_tenant', @tenant, false);";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "tenant";
        parameter.Value = tenant.OrganisationId?.ToString() ?? "";
        command.Parameters.Add(parameter);
        return command;
    }
}
