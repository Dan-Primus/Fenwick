using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Media;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.Media;

public class ImageAssetServiceTests
{
    /// <summary>In-memory byte store, so lifecycle tests never touch disk.</summary>
    private sealed class FakeImageStore : IImageStore
    {
        public Dictionary<string, byte[]> Staging { get; } = [];
        public Dictionary<string, byte[]> Approved { get; } = [];

        public Task<string> SaveToStagingAsync(byte[] bytes, string extension, CancellationToken cancellationToken = default)
        {
            var key = Guid.NewGuid().ToString("N") + (extension.StartsWith('.') ? extension : "." + extension);
            Staging[key] = bytes;
            return Task.FromResult(key);
        }

        public Task<string> PromoteAsync(string stagingKey, CancellationToken cancellationToken = default)
        {
            Approved[stagingKey] = Staging[stagingKey];
            Staging.Remove(stagingKey);
            return Task.FromResult(stagingKey);
        }

        public Task<byte[]?> ReadStagingAsync(string stagingKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(Staging.TryGetValue(stagingKey, out var b) ? b : null);

        public Task<byte[]?> ReadApprovedAsync(string approvedKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(Approved.TryGetValue(approvedKey, out var b) ? b : null);

        public Task DeleteStagingAsync(string stagingKey, CancellationToken cancellationToken = default)
        {
            Staging.Remove(stagingKey);
            return Task.CompletedTask;
        }
    }

    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static GeneratedImage Image() =>
        new([9, 8, 7], "image/png", "p1:fenwick_0001.png");

    [Fact]
    public async Task Stage_CreatesPendingAssetWithStagedBytes_NotYetServeable()
    {
        await using var db = NewDb();
        var store = new FakeImageStore();
        var service = new ImageAssetService(db, store);
        var characterId = Guid.NewGuid();

        var asset = await service.StageAsync(Image(), ImageSource.Generated, characterId);

        Assert.Equal(ImageStatus.Pending, asset.Status);
        Assert.NotNull(asset.StoragePathStaging);
        Assert.Null(asset.FilePath);
        Assert.Equal(characterId, asset.CharacterId);
        Assert.Equal("p1:fenwick_0001.png", asset.SourceReference);
        Assert.Single(store.Staging);

        Assert.Null(await service.GetApprovedAsync(asset.ImageAssetId)); // fail-closed
    }

    [Fact]
    public async Task Approve_PromotesBytesAndMakesTheAssetServeable()
    {
        await using var db = NewDb();
        var store = new FakeImageStore();
        var service = new ImageAssetService(db, store);
        var asset = await service.StageAsync(Image(), ImageSource.Generated, null);

        var approved = await service.ApproveAsync(asset.ImageAssetId);

        Assert.Equal(ImageStatus.Approved, approved.Status);
        Assert.NotNull(approved.FilePath);
        Assert.Null(approved.StoragePathStaging);
        Assert.Empty(store.Staging);
        Assert.Single(store.Approved);

        var served = await service.GetApprovedAsync(asset.ImageAssetId);
        Assert.NotNull(served);
        Assert.Equal(new byte[] { 9, 8, 7 }, served!.Bytes);
        Assert.Equal("image/png", served.MediaType);
    }

    [Fact]
    public async Task Reject_DiscardsStagedBytes_AndIsNeverServeable()
    {
        await using var db = NewDb();
        var store = new FakeImageStore();
        var service = new ImageAssetService(db, store);
        var asset = await service.StageAsync(Image(), ImageSource.Generated, null);

        var rejected = await service.RejectAsync(asset.ImageAssetId);

        Assert.Equal(ImageStatus.Rejected, rejected.Status);
        Assert.Empty(store.Staging);
        Assert.Empty(store.Approved);
        Assert.Null(await service.GetApprovedAsync(asset.ImageAssetId));
    }

    [Fact]
    public async Task Quarantine_KeepsStagedBytes_ButIsNotServeable()
    {
        await using var db = NewDb();
        var store = new FakeImageStore();
        var service = new ImageAssetService(db, store);
        var asset = await service.StageAsync(Image(), ImageSource.Uploaded, null);

        var quarantined = await service.QuarantineAsync(asset.ImageAssetId);

        Assert.Equal(ImageStatus.Quarantined, quarantined.Status);
        Assert.Single(store.Staging); // kept for human review
        Assert.Null(await service.GetApprovedAsync(asset.ImageAssetId));
    }

    [Fact]
    public async Task Approve_IsIdempotent()
    {
        await using var db = NewDb();
        var service = new ImageAssetService(db, new FakeImageStore());
        var asset = await service.StageAsync(Image(), ImageSource.Generated, null);

        await service.ApproveAsync(asset.ImageAssetId);
        var again = await service.ApproveAsync(asset.ImageAssetId);

        Assert.Equal(ImageStatus.Approved, again.Status);
    }

    [Fact]
    public async Task RejectedAsset_CannotBeApproved()
    {
        await using var db = NewDb();
        var service = new ImageAssetService(db, new FakeImageStore());
        var asset = await service.StageAsync(Image(), ImageSource.Generated, null);
        await service.RejectAsync(asset.ImageAssetId);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApproveAsync(asset.ImageAssetId));
    }

    [Fact]
    public async Task ApprovedAsset_CannotBeRejected()
    {
        await using var db = NewDb();
        var service = new ImageAssetService(db, new FakeImageStore());
        var asset = await service.StageAsync(Image(), ImageSource.Generated, null);
        await service.ApproveAsync(asset.ImageAssetId);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RejectAsync(asset.ImageAssetId));
    }

    [Fact]
    public async Task GetApproved_UnknownId_ReturnsNull()
    {
        await using var db = NewDb();
        var service = new ImageAssetService(db, new FakeImageStore());

        Assert.Null(await service.GetApprovedAsync(Guid.NewGuid()));
    }
}
