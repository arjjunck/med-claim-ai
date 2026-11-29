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
        var connectionString = ResolveConnectionString(configuration);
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

    /// <summary>
    /// ConnectionStrings:DefaultConnection, or (when it is not set) one built from Database:Host, :Port,
    /// :Name, :Username and :Password. The second form is for platforms that inject the password as its
    /// own secret, such as ECS with an RDS-managed password in Secrets Manager.
    /// </summary>
    public static string? ResolveConnectionString(IConfiguration configuration)
    {
        var configured = configuration.GetConnectionString("DefaultConnection");
        var host = configuration["Database:Host"];
        if (!string.IsNullOrWhiteSpace(configured) || string.IsNullOrWhiteSpace(host))
            return configured;

        return new Npgsql.NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = int.TryParse(configuration["Database:Port"], out var port) ? port : 5432,
            Database = configuration["Database:Name"] ?? "mediclaim_ai",
            Username = configuration["Database:Username"],
            Password = configuration["Database:Password"],
            SslMode = Enum.TryParse<Npgsql.SslMode>(configuration["Database:SslMode"], true, out var ssl) ? ssl : Npgsql.SslMode.Prefer
        }.ConnectionString;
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
