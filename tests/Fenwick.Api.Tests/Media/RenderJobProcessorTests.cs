using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Media;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.Media;

public class RenderJobProcessorTests
{
    private sealed class StubRenderer(Func<PortraitResult> result) : IPortraitRenderer
    {
        public Task<PortraitResult> RenderPortraitAsync(
            Guid sessionId, Guid characterId, CancellationToken cancellationToken = default) =>
            Task.FromResult(result());
    }

    private sealed class ThrowingRenderer(Exception error) : IPortraitRenderer
    {
        public Task<PortraitResult> RenderPortraitAsync(
            Guid sessionId, Guid characterId, CancellationToken cancellationToken = default) =>
            throw error;
    }

    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    [Fact]
    public async Task SuccessfulRender_MarksTheJobSucceeded()
    {
        await using var db = NewDb();
        var jobs = new RenderJobService(db);
        var job = await jobs.EnqueueAsync(Guid.NewGuid(), Guid.NewGuid());
        var assetId = Guid.NewGuid();
        var processor = new RenderJobProcessor(new StubRenderer(() => new PortraitResult(assetId, ImageStatus.Approved)), jobs);

        await processor.ProcessAsync(job);

        var reloaded = await jobs.GetAsync(job.RenderJobId);
        Assert.Equal(RenderJobStatus.Succeeded, reloaded!.Status);
        Assert.Equal(assetId, reloaded.ImageAssetId);
    }

    [Fact]
    public async Task FailedRender_MarksTheJobFailed_AndNeverThrows()
    {
        await using var db = NewDb();
        var jobs = new RenderJobService(db);
        var job = await jobs.EnqueueAsync(Guid.NewGuid(), Guid.NewGuid());
        var processor = new RenderJobProcessor(
            new ThrowingRenderer(new ImageGenerationException("ComfyUI is unreachable.")), jobs);

        await processor.ProcessAsync(job); // must not throw

        var reloaded = await jobs.GetAsync(job.RenderJobId);
        Assert.Equal(RenderJobStatus.Failed, reloaded!.Status);
        Assert.Contains("unreachable", reloaded.Error);
    }
}
