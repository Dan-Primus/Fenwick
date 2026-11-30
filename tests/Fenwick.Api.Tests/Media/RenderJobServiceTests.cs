using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Media;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.Media;

public class RenderJobServiceTests
{
    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    [Fact]
    public async Task Enqueue_CreatesAQueuedJob()
    {
        await using var db = NewDb();
        var job = await new RenderJobService(db).EnqueueAsync(Guid.NewGuid(), Guid.NewGuid());

        Assert.Equal(RenderJobStatus.Queued, job.Status);
        Assert.Null(job.ImageAssetId);
    }

    [Fact]
    public async Task ClaimNextQueued_ReturnsOldestAndMarksItRunning()
    {
        await using var db = NewDb();
        var service = new RenderJobService(db);
        var first = await service.EnqueueAsync(Guid.NewGuid(), Guid.NewGuid());
        await Task.Delay(5);
        await service.EnqueueAsync(Guid.NewGuid(), Guid.NewGuid());

        var claimed = await service.ClaimNextQueuedAsync();

        Assert.NotNull(claimed);
        Assert.Equal(first.RenderJobId, claimed!.RenderJobId);
        Assert.Equal(RenderJobStatus.Running, claimed.Status);
    }

    [Fact]
    public async Task ClaimNextQueued_ReturnsNull_WhenNoneQueued()
    {
        await using var db = NewDb();
        Assert.Null(await new RenderJobService(db).ClaimNextQueuedAsync());
    }

    [Fact]
    public async Task Complete_SetsSucceededWithTheAsset()
    {
        await using var db = NewDb();
        var service = new RenderJobService(db);
        var job = await service.EnqueueAsync(Guid.NewGuid(), Guid.NewGuid());
        var assetId = Guid.NewGuid();

        await service.CompleteAsync(job.RenderJobId, assetId);

        var reloaded = await service.GetAsync(job.RenderJobId);
        Assert.Equal(RenderJobStatus.Succeeded, reloaded!.Status);
        Assert.Equal(assetId, reloaded.ImageAssetId);
    }

    [Fact]
    public async Task Fail_SetsFailedWithTheError()
    {
        await using var db = NewDb();
        var service = new RenderJobService(db);
        var job = await service.EnqueueAsync(Guid.NewGuid(), Guid.NewGuid());

        await service.FailAsync(job.RenderJobId, "backend unreachable");

        var reloaded = await service.GetAsync(job.RenderJobId);
        Assert.Equal(RenderJobStatus.Failed, reloaded!.Status);
        Assert.Equal("backend unreachable", reloaded.Error);
    }
}
