using MediClaim.Domain.Entities;
using MediClaim.Infrastructure;
using MediClaim.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MediClaim.Api.Services;

/// <summary>
/// Postgres-backed job queue. Jobs are rows in IngestionJobs; a worker claims one with
/// FOR UPDATE SKIP LOCKED, so several API instances can run workers without taking the same job, and
/// queued work survives restarts. <see cref="Signal"/> wakes the worker immediately after an enqueue
/// instead of waiting for the next poll.
/// </summary>
public class IngestionQueue
{
    private readonly SemaphoreSlim _signal = new(0);

    public void Signal() => _signal.Release();

    public async Task WaitAsync(TimeSpan pollInterval, CancellationToken cancellationToken)
    {
        try { await _signal.WaitAsync(pollInterval, cancellationToken); }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Claims the next due job across all tenants. Runs on the maintenance (owner) connection because the
    /// worker does not know the tenant until it has the job; processing then runs as that tenant.
    /// Jobs stuck in Processing longer than <paramref name="stuckAfter"/> (a crashed worker) are reclaimed.
    /// </summary>
    public static async Task<(Guid JobId, Guid OrganisationId)?> ClaimNextAsync(string? connectionString, TimeSpan stuckAfter, CancellationToken cancellationToken)
    {
        await using var db = DependencyInjection.CreateMaintenanceContext(connectionString);
        var stuckBefore = DateTime.UtcNow - stuckAfter;
        var claimed = await db.Database.SqlQuery<ClaimedJob>($"""
            UPDATE "IngestionJobs" j
            SET "Status" = {IngestionStatus.Processing}, "StartedAt" = now(), "Attempts" = j."Attempts" + 1
            WHERE j."Id" = (
                SELECT "Id" FROM "IngestionJobs"
                WHERE ("Status" = {IngestionStatus.Queued} AND "NextAttemptAt" <= now())
                   OR ("Status" = {IngestionStatus.Processing} AND "StartedAt" < {stuckBefore})
                ORDER BY "CreatedAt"
                FOR UPDATE SKIP LOCKED
                LIMIT 1)
            RETURNING j."Id" AS "JobId", j."OrganisationId"
            """).ToListAsync(cancellationToken);
        return claimed.Count == 0 ? null : (claimed[0].JobId, claimed[0].OrganisationId);
    }

    private sealed class ClaimedJob
    {
        public Guid JobId { get; set; }
        public Guid OrganisationId { get; set; }
    }
}
