using MediClaim.Domain.Entities;
using MediClaim.Infrastructure.Data;

namespace MediClaim.Api.Services;

/// <summary>
/// Background ingestion. Claims a job, processes it as the job's tenant (so RLS applies to everything it
/// writes), and records the result. Failures are retried up to <see cref="MaxAttempts"/> times with
/// exponential backoff and jitter; the uploaded bytes are cleared when the job finishes either way.
/// </summary>
public class IngestionWorker : BackgroundService
{
    public const int MaxAttempts = 3;

    private readonly IServiceScopeFactory _scopes;
    private readonly IngestionQueue _queue;
    private readonly IConfiguration _configuration;
    private readonly ILogger<IngestionWorker> _logger;

    public IngestionWorker(IServiceScopeFactory scopes, IngestionQueue queue, IConfiguration configuration, ILogger<IngestionWorker> logger)
    {
        _scopes = scopes;
        _queue = queue;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var connectionString = MediClaim.Infrastructure.DependencyInjection.ResolveConnectionString(_configuration);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var claimed = await IngestionQueue.ClaimNextAsync(connectionString, TimeSpan.FromMinutes(10), stoppingToken);
                if (claimed is null)
                {
                    await _queue.WaitAsync(TimeSpan.FromSeconds(5), stoppingToken);
                    continue;
                }
                await ProcessAsync(claimed.Value.JobId, claimed.Value.OrganisationId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Ingestion worker loop failed; retrying shortly.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task ProcessAsync(Guid jobId, Guid organisationId, CancellationToken cancellationToken)
    {
        using var scope = _scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<HttpTenantContext>().Override(organisationId);
        var db = scope.ServiceProvider.GetRequiredService<MediClaimDbContext>();
        var ingestion = scope.ServiceProvider.GetRequiredService<DocumentIngestionService>();

        var job = await db.IngestionJobs.FindAsync(new object[] { jobId }, cancellationToken);
        if (job?.Content is null)
            return;

        try
        {
            var outcome = await ingestion.IngestAsync(job.UserId, job.FileName, job.Content, cancellationToken);
            if (outcome.Error is not null)
                Finish(job, IngestionStatus.Failed, outcome.Error); // bad input: retrying will not help
            else
            {
                job.DocumentId = outcome.Document!.Id;
                Finish(job, IngestionStatus.Succeeded, null);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (job.Attempts >= MaxAttempts)
            {
                Finish(job, IngestionStatus.Failed, Truncate(ex.Message));
            }
            else
            {
                var delay = TimeSpan.FromSeconds(Math.Pow(2, job.Attempts) * 5 + Random.Shared.NextDouble() * 3);
                job.Status = IngestionStatus.Queued;
                job.NextAttemptAt = DateTime.UtcNow + delay;
                job.Error = Truncate(ex.Message);
                _logger.LogWarning(ex, "Ingestion job {JobId} attempt {Attempt} failed; retrying in {Delay}", jobId, job.Attempts, delay);
            }
        }
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private void Finish(IngestionJob job, string status, string? error)
    {
        job.Status = status;
        job.Error = error;
        job.CompletedAt = DateTime.UtcNow;
        job.Content = null;
        _logger.LogInformation("Ingestion job {JobId} {Status} after {Attempts} attempt(s)", job.Id, status, job.Attempts);
    }

    private static string Truncate(string message) => message.Length > 2000 ? message[..2000] : message;
}
