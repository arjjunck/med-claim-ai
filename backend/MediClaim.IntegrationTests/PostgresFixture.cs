using MediClaim.Domain.Entities;
using MediClaim.Infrastructure;
using MediClaim.Infrastructure.Data;
using MediClaim.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using Testcontainers.PostgreSql;

namespace MediClaim.IntegrationTests;

/// <summary>
/// One real Postgres (with pgvector) per test run. Applies every migration, then seeds two organisations,
/// each with a user, a document and a chunk. Seeding uses the maintenance context, which connects as the
/// container's superuser and is therefore not subject to row-level security.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder()
        .WithImage("pgvector/pgvector:pg17")
        .Build();

    public Guid OrgA { get; } = Guid.NewGuid();
    public Guid OrgB { get; } = Guid.NewGuid();
    public Guid DocumentA { get; } = Guid.NewGuid();
    public Guid DocumentB { get; } = Guid.NewGuid();
    public float[] EmbeddingA { get; } = RandomEmbedding(1);

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        await using var db = DependencyInjection.CreateMaintenanceContext(ConnectionString);
        await db.Database.MigrateAsync();

        foreach (var (org, document, name, seed) in new[] { (OrgA, DocumentA, "A", 1), (OrgB, DocumentB, "B", 2) })
        {
            var userId = Guid.NewGuid();
            db.Organisations.Add(new Organisation { Id = org, Name = $"Organisation {name}" });
            db.Users.Add(new AppUser { Id = userId, OrganisationId = org, FullName = name, Email = $"{name}@example.test", PasswordHash = "x" });
            db.Documents.Add(new UploadedDocument
            {
                Id = document,
                OrganisationId = org,
                UserId = userId,
                FileName = $"policy-{name}.pdf",
                Chunks =
                {
                    new DocumentChunk
                    {
                        OrganisationId = org,
                        ChunkIndex = 1,
                        SourcePage = "1",
                        Content = $"Organisation {name} secret policy: dental treatment is covered after an accident.",
                        Embedding = new HalfVector(RandomEmbedding(seed).Select(v => (Half)v).ToArray())
                    }
                }
            });
        }
        await db.SaveChangesAsync();
    }

    /// <summary>A context as the API builds it: tenant interceptors on, acting for <paramref name="organisationId"/>.</summary>
    public MediClaimDbContext ContextFor(Guid? organisationId)
    {
        var tenant = new FixedTenantContext(organisationId);
        var options = new DbContextOptionsBuilder<MediClaimDbContext>();
        DependencyInjection.Configure(options, ConnectionString);
        options.AddInterceptors(new TenantSaveChangesInterceptor(tenant), new TenantConnectionInterceptor(tenant));
        return new MediClaimDbContext(options.Options);
    }

    public MediClaimDbContext MaintenanceContext() => DependencyInjection.CreateMaintenanceContext(ConnectionString);

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    private static float[] RandomEmbedding(int seed)
    {
        var random = new Random(seed);
        return Enumerable.Range(0, 2048).Select(_ => (float)(random.NextDouble() * 2 - 1) / 45).ToArray();
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
