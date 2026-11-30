namespace Fenwick.Api.Media;

/// <summary>
/// In-process background worker (P4) that drains the render-job queue: claim the oldest queued job,
/// process it, repeat; idle a moment when the queue is empty. Each job runs in its own DI scope so
/// scoped services (the DbContext, the pipeline) are fresh. A real deployment could swap this for an
/// external queue worker without touching the pipeline.
/// </summary>
public sealed class PortraitRenderWorker(IServiceScopeFactory scopeFactory, ILogger<PortraitRenderWorker> logger)
    : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processedOne = await DrainOneAsync(stoppingToken);
                if (!processedOne)
                {
                    await Task.Delay(IdleDelay, stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                break; // shutting down
            }
            catch (Exception ex)
            {
                // Never let the loop die; back off briefly and try again.
                logger.LogError(ex, "Render worker iteration failed.");
                await Task.Delay(IdleDelay, stoppingToken);
            }
        }
    }

    private async Task<bool> DrainOneAsync(CancellationToken stoppingToken)
    {
        using var scope = scopeFactory.CreateScope();
        var jobs = scope.ServiceProvider.GetRequiredService<RenderJobService>();

        var job = await jobs.ClaimNextQueuedAsync(stoppingToken);
        if (job is null)
        {
            return false;
        }

        var processor = scope.ServiceProvider.GetRequiredService<RenderJobProcessor>();
        await processor.ProcessAsync(job, stoppingToken);
        return true;
    }
}
