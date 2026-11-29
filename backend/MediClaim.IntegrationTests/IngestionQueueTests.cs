using MediClaim.Api.Services;
using MediClaim.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MediClaim.IntegrationTests;

[Collection(PostgresCollection.Name)]
public class IngestionQueueTests(PostgresFixture db)
{
    [Fact]
    public async Task Concurrent_workers_never_claim_the_same_job()
    {
        var jobId = await EnqueueAsync(DateTime.UtcNow.AddSeconds(-1));

        // Eight workers race for one job; FOR UPDATE SKIP LOCKED lets exactly one win.
        var claims = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            IngestionQueue.ClaimNextAsync(db.ConnectionString, TimeSpan.FromMinutes(10), CancellationToken.None)));

        Assert.Single(claims, c => c?.JobId == jobId);
        await using var check = db.MaintenanceContext();
        var job = await check.IngestionJobs.SingleAsync(j => j.Id == jobId);
        Assert.Equal(IngestionStatus.Processing, job.Status);
        Assert.Equal(1, job.Attempts);
    }

    [Fact]
    public async Task Jobs_waiting_for_a_retry_are_not_claimed_early()
    {
        var jobId = await EnqueueAsync(DateTime.UtcNow.AddMinutes(5));

        var claimed = await IngestionQueue.ClaimNextAsync(db.ConnectionString, TimeSpan.FromMinutes(10), CancellationToken.None);

        Assert.NotEqual(jobId, claimed?.JobId);
    }

    private async Task<Guid> EnqueueAsync(DateTime nextAttemptAt)
    {
        await using var context = db.MaintenanceContext();
        var userId = await context.Users.Where(u => u.OrganisationId == db.OrgA).Select(u => u.Id).FirstAsync();
        var job = new IngestionJob
        {
            OrganisationId = db.OrgA,
            UserId = userId,
            FileName = "queued.pdf",
            Content = new byte[] { 1 },
            NextAttemptAt = nextAttemptAt
        };
        context.IngestionJobs.Add(job);
        await context.SaveChangesAsync();
        return job.Id;
    }
}
