using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Media;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.Media;

public class ImageModerationServiceTests
{
    private sealed class FakeImageStore : IImageStore
    {
        public Dictionary<string, byte[]> Staging { get; } = [];
        public Dictionary<string, byte[]> Approved { get; } = [];

        public Task<string> SaveToStagingAsync(byte[] bytes, string extension, CancellationToken ct = default)
        {
            var key = Guid.NewGuid().ToString("N") + (extension.StartsWith('.') ? extension : "." + extension);
            Staging[key] = bytes;
            return Task.FromResult(key);
        }

        public Task<string> PromoteAsync(string stagingKey, CancellationToken ct = default)
        {
            Approved[stagingKey] = Staging[stagingKey];
            Staging.Remove(stagingKey);
            return Task.FromResult(stagingKey);
        }

        public Task<byte[]?> ReadStagingAsync(string stagingKey, CancellationToken ct = default) =>
            Task.FromResult(Staging.TryGetValue(stagingKey, out var b) ? b : null);

        public Task<byte[]?> ReadApprovedAsync(string approvedKey, CancellationToken ct = default) =>
            Task.FromResult(Approved.TryGetValue(approvedKey, out var b) ? b : null);

        public Task DeleteStagingAsync(string stagingKey, CancellationToken ct = default)
        {
            Staging.Remove(stagingKey);
            return Task.CompletedTask;
        }
    }

    /// <summary>Forces a chosen outcome, so lifecycle wiring is tested independent of scorer policy.</summary>
    private sealed class StubScorer(ModerationOutcome outcome) : IImageModerationScorer
    {
        public Task<ModerationVerdict> ScoreAsync(byte[] bytes, ImageSource source, CancellationToken ct = default) =>
            Task.FromResult(new ModerationVerdict(outcome, new Dictionary<string, double> { ["x"] = 0.1 }, "stub"));
    }

    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static GeneratedImage Image() => new([4, 5, 6], "image/png", "p1:f.png");

    private static (ImageModerationService Mod, ImageAssetService Assets, FakeImageStore Store) Build(
        FenwickDbContext db, IImageModerationScorer scorer)
    {
        var store = new FakeImageStore();
        var assets = new ImageAssetService(db, store);
        return (new ImageModerationService(db, store, scorer, assets), assets, store);
    }

    [Fact]
    public async Task Approve_PromotesAndWritesACurrentAutoScore()
    {
        await using var db = NewDb();
        var (mod, assets, _) = Build(db, new StubScorer(ModerationOutcome.Approve));
        var asset = await assets.StageAsync(Image(), ImageSource.Generated, null);

        var result = await mod.ScoreAndApplyAsync(asset.ImageAssetId);

        Assert.Equal(ImageStatus.Approved, result.Status);
        Assert.NotNull(await assets.GetApprovedAsync(asset.ImageAssetId));

        var score = Assert.Single(db.ImageScores);
        Assert.Equal(ScoredBy.Auto, score.ScoredBy);
        Assert.True(score.IsCurrent);
        Assert.Equal(asset.ImageAssetId, score.ImageAssetId);
    }

    [Fact]
    public async Task Quarantine_HoldsTheAsset_NotServeable()
    {
        await using var db = NewDb();
        var (mod, assets, store) = Build(db, new StubScorer(ModerationOutcome.Quarantine));
        var asset = await assets.StageAsync(Image(), ImageSource.Uploaded, null);

        var result = await mod.ScoreAndApplyAsync(asset.ImageAssetId);

        Assert.Equal(ImageStatus.Quarantined, result.Status);
        Assert.Single(store.Staging); // bytes kept for review
        Assert.Null(await assets.GetApprovedAsync(asset.ImageAssetId));
        Assert.Single(db.ImageScores);
    }

    [Fact]
    public async Task Reject_DiscardsStagedBytes()
    {
        await using var db = NewDb();
        var (mod, assets, store) = Build(db, new StubScorer(ModerationOutcome.Reject));
        var asset = await assets.StageAsync(Image(), ImageSource.Uploaded, null);

        var result = await mod.ScoreAndApplyAsync(asset.ImageAssetId);

        Assert.Equal(ImageStatus.Rejected, result.Status);
        Assert.Empty(store.Staging);
        Assert.Null(await assets.GetApprovedAsync(asset.ImageAssetId));
    }

    [Fact]
    public async Task ReScoring_KeepsOnlyTheLatestScoreCurrent()
    {
        await using var db = NewDb();
        // First quarantine (keeps staged bytes), then re-score to approve.
        var store = new FakeImageStore();
        var assets = new ImageAssetService(db, store);
        var asset = await assets.StageAsync(Image(), ImageSource.Uploaded, null);

        await new ImageModerationService(db, store, new StubScorer(ModerationOutcome.Quarantine), assets)
            .ScoreAndApplyAsync(asset.ImageAssetId);
        await new ImageModerationService(db, store, new StubScorer(ModerationOutcome.Approve), assets)
            .ScoreAndApplyAsync(asset.ImageAssetId);

        var scores = db.ImageScores.Where(s => s.ImageAssetId == asset.ImageAssetId).ToList();
        Assert.Equal(2, scores.Count);
        Assert.Single(scores, s => s.IsCurrent); // exactly one current
        Assert.Equal(ImageStatus.Approved, (await db.ImageAssets.FindAsync(asset.ImageAssetId))!.Status);
    }

    [Fact]
    public async Task GeneratedImage_ThroughThePlaceholderScorer_IsApprovedAndServeable()
    {
        await using var db = NewDb();
        var (mod, assets, _) = Build(db, new PlaceholderImageModerationScorer());
        var asset = await assets.StageAsync(Image(), ImageSource.Generated, Guid.NewGuid());

        var result = await mod.ScoreAndApplyAsync(asset.ImageAssetId);

        Assert.Equal(ImageStatus.Approved, result.Status);
        Assert.NotNull(await assets.GetApprovedAsync(asset.ImageAssetId));
    }

    [Fact]
    public async Task ScoringAnAssetWithNoStagedBytes_Throws()
    {
        await using var db = NewDb();
        var (mod, assets, _) = Build(db, new StubScorer(ModerationOutcome.Approve));
        var asset = await assets.StageAsync(Image(), ImageSource.Generated, null);
        await assets.ApproveAsync(asset.ImageAssetId); // now has no staging key

        await Assert.ThrowsAsync<InvalidOperationException>(() => mod.ScoreAndApplyAsync(asset.ImageAssetId));
    }
}
