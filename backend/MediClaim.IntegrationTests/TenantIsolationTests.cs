using MediClaim.Domain.Entities;
using MediClaim.Infrastructure.Search;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MediClaim.IntegrationTests;

/// <summary>
/// Proves tenant isolation in the database itself, not in application code: these queries have no
/// OrganisationId filter, so only the row-level security policies can be stopping them.
/// </summary>
[Collection(PostgresCollection.Name)]
public class TenantIsolationTests(PostgresFixture db)
{
    [Fact]
    public async Task Tenant_sees_only_its_own_documents_and_chunks()
    {
        await using var context = db.ContextFor(db.OrgA);

        var documents = await context.Documents.Select(d => d.Id).ToListAsync();
        var chunkOrgs = await context.DocumentChunks.Select(c => c.OrganisationId).Distinct().ToListAsync();

        Assert.Equal(new[] { db.DocumentA }, documents);
        Assert.Equal(new[] { db.OrgA }, chunkOrgs);
    }

    [Fact]
    public async Task Tenant_B_cannot_read_tenant_A_chunks_even_by_id()
    {
        await using var context = db.ContextFor(db.OrgB);

        var leaked = await context.DocumentChunks.CountAsync(c => c.DocumentId == db.DocumentA);

        Assert.Equal(0, leaked);
    }

    [Fact]
    public async Task Tenant_B_hybrid_search_on_tenant_A_document_returns_nothing()
    {
        // Raw SQL (vector + full-text) bypasses EF query filters; RLS still applies.
        await using var context = db.ContextFor(db.OrgB);
        var search = new HybridSearchService(context);

        var results = await search.SearchAsync("dental accident", db.EmbeddingA, db.DocumentA, candidates: 30);

        Assert.Empty(results);
    }

    [Fact]
    public async Task Tenant_A_hybrid_search_finds_its_own_chunk()
    {
        await using var context = db.ContextFor(db.OrgA);
        var search = new HybridSearchService(context);

        var results = await search.SearchAsync("dental accident", db.EmbeddingA, db.DocumentA, candidates: 30);

        Assert.Single(results);
        Assert.Contains("Organisation A", results[0].Content);
    }

    [Fact]
    public async Task Without_a_tenant_nothing_is_visible()
    {
        await using var context = db.ContextFor(organisationId: null);

        Assert.Equal(0, await context.Documents.CountAsync());
        Assert.Equal(0, await context.DocumentChunks.CountAsync());
    }

    [Fact]
    public async Task Tenant_B_cannot_insert_a_row_into_tenant_A()
    {
        await using var context = db.ContextFor(db.OrgB);
        var user = await context.Users.FirstAsync(u => u.OrganisationId == db.OrgB);
        context.Documents.Add(new UploadedDocument { OrganisationId = db.OrgA, UserId = user.Id, FileName = "forged.pdf" });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        var postgres = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, postgres.SqlState); // RLS WITH CHECK violation
    }

    [Fact]
    public async Task New_rows_get_the_current_tenant_automatically()
    {
        await using var context = db.ContextFor(db.OrgB);
        var user = await context.Users.FirstAsync(u => u.OrganisationId == db.OrgB);
        var document = new UploadedDocument { UserId = user.Id, FileName = "stamped.pdf" };
        context.Documents.Add(document);

        await context.SaveChangesAsync();

        Assert.Equal(db.OrgB, document.OrganisationId);
    }

    [Fact]
    public async Task Superuser_connection_bypasses_rls_which_is_why_the_app_switches_role()
    {
        // Documents the trap: policies alone do nothing for a superuser. The maintenance context
        // (migrations) connects this way and sees both tenants.
        await using var context = db.MaintenanceContext();

        var organisations = await context.Documents.Select(d => d.OrganisationId).Distinct().CountAsync();

        Assert.True(organisations >= 2);
    }
}
