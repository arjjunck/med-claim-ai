using MediClaim.Infrastructure.Data;
using MediClaim.Infrastructure.Documents;
using MediClaim.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MediClaim.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        var rowLevelSecurity = !string.Equals(configuration["Database:RowLevelSecurity"], "false", StringComparison.OrdinalIgnoreCase);

        // The API replaces this with a tenant read from the signed-in user's token.
        services.TryAddScoped<ITenantContext>(_ => new FixedTenantContext(null));

        services.AddDbContext<MediClaimDbContext>((provider, options) =>
        {
            Configure(options, connectionString);
            var tenant = provider.GetRequiredService<ITenantContext>();
            options.AddInterceptors(new TenantSaveChangesInterceptor(tenant));
            if (rowLevelSecurity)
                options.AddInterceptors(new TenantConnectionInterceptor(tenant));
        });
        services.AddScoped<PdfTextExtractor>();
        return services;
    }

    public static void Configure(DbContextOptionsBuilder options, string? connectionString) =>
        options.UseNpgsql(connectionString, npgsql => npgsql.UseVector());

    /// <summary>
    /// A context without tenant interceptors, connected as the configured (owner) user. Only for
    /// migrations and maintenance: it is not subject to row-level security.
    /// </summary>
    public static MediClaimDbContext CreateMaintenanceContext(string? connectionString)
    {
        var options = new DbContextOptionsBuilder<MediClaimDbContext>();
        Configure(options, connectionString);
        return new MediClaimDbContext(options.Options);
    }
}
