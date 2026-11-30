using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Media;

/// <summary>
/// The render-job queue (P4): enqueue, read, and the worker's claim/complete/fail transitions. Jobs
/// are durable rows, so work survives a restart. A single worker drains the queue, so a plain
/// "oldest queued" claim is race-free here; a multi-worker deployment would add row locking.
/// </summary>
public sealed class RenderJobService(FenwickDbContext db)
{
    public async Task<RenderJob> EnqueueAsync(Guid sessionId, Guid characterId, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var job = new RenderJob
        {
            RenderJobId = Guid.NewGuid(),
            SessionId = sessionId,
            CharacterId = characterId,
            Status = RenderJobStatus.Queued,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.RenderJobs.Add(job);
        await db.SaveChangesAsync(cancellationToken);
        return job;
    }

    public async Task<RenderJob?> GetAsync(Guid renderJobId, CancellationToken cancellationToken = default) =>
        await db.RenderJobs.AsNoTracking().FirstOrDefaultAsync(j => j.RenderJobId == renderJobId, cancellationToken);

    /// <summary>Claims the oldest queued job by moving it to Running, or returns null if none wait.</summary>
    public async Task<RenderJob?> ClaimNextQueuedAsync(CancellationToken cancellationToken = default)
    {
        var job = await db.RenderJobs
            .Where(j => j.Status == RenderJobStatus.Queued)
            .OrderBy(j => j.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (job is null)
        {
            return null;
        }

        job.Status = RenderJobStatus.Running;
        job.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return job;
    }

    public async Task CompleteAsync(Guid renderJobId, Guid imageAssetId, CancellationToken cancellationToken = default)
    {
        var job = await FindAsync(renderJobId, cancellationToken);
        job.Status = RenderJobStatus.Succeeded;
        job.ImageAssetId = imageAssetId;
        job.Error = null;
        job.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task FailAsync(Guid renderJobId, string error, CancellationToken cancellationToken = default)
    {
        var job = await FindAsync(renderJobId, cancellationToken);
        job.Status = RenderJobStatus.Failed;
        job.Error = error.Length <= 500 ? error : error[..500];
        job.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<RenderJob> FindAsync(Guid renderJobId, CancellationToken cancellationToken) =>
        await db.RenderJobs.FirstOrDefaultAsync(j => j.RenderJobId == renderJobId, cancellationToken)
        ?? throw new KeyNotFoundException($"Render job {renderJobId} not found.");
}
