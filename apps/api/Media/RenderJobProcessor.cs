using Fenwick.Api.Domain;

namespace Fenwick.Api.Media;

/// <summary>
/// Processes one claimed render job: runs the full synchronous portrait pipeline and records the
/// outcome on the job. Any failure (a refused subject, an unreachable backend, anything) is caught and
/// written to the job as Failed — a bad job never takes the worker down.
/// </summary>
public sealed class RenderJobProcessor(IPortraitRenderer renderer, RenderJobService jobs)
{
    public async Task ProcessAsync(RenderJob job, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        try
        {
            var result = await renderer.RenderPortraitAsync(job.SessionId, job.CharacterId, cancellationToken);
            await jobs.CompleteAsync(job.RenderJobId, result.ImageAssetId, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw; // shutdown — leave the job Running so it is retried next start
        }
        catch (Exception ex)
        {
            await jobs.FailAsync(job.RenderJobId, ex.Message, cancellationToken);
        }
    }
}
