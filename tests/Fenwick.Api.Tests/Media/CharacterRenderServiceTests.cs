using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Media;
using Fenwick.Api.Rating;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fenwick.Api.Tests.Media;

public class CharacterRenderServiceTests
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

    private sealed class SpyGenerationClient : IImageGenerationClient
    {
        public int Calls { get; private set; }
        public ImagePrompt? LastPrompt { get; private set; }

        public Task<GeneratedImage> GenerateAsync(ImagePrompt prompt, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastPrompt = prompt;
            return Task.FromResult(new GeneratedImage([1, 2, 3], "image/png", "stub:portrait.png"));
        }
    }

    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static CharacterRenderService Build(FenwickDbContext db, IImageGenerationClient generation)
    {
        var store = new FakeImageStore();
        var assets = new ImageAssetService(db, store);
        var moderation = new ImageModerationService(db, store, new PlaceholderImageModerationScorer(), assets);
        var lora = new LoraGovernanceService(db, Options.Create(new ImageGenerationOptions { BaseModel = "sdxl" }));
        return new CharacterRenderService(db, new ImagePromptAssembler(), lora, generation, assets, moderation);
    }

    private static async Task<Guid> SeedSessionAsync(FenwickDbContext db, bool commercial = false)
    {
        var id = Guid.NewGuid();
        db.Sessions.Add(new Session
        {
            SessionId = id,
            OwnerUserId = "u1",
            CreatedAt = DateTimeOffset.UtcNow,
            LastActiveAt = DateTimeOffset.UtcNow,
            Modes = new SessionModes { SessionId = id, CommercialMode = commercial, ContentRating = ContentRating.PG }
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task<Guid> SeedCharacterAsync(FenwickDbContext db, int age, Guid? loraId = null)
    {
        var id = Guid.NewGuid();
        var character = new Character
        {
            CharacterId = id,
            Name = "Mabel",
            CharacterType = CharacterType.Npc,
            LockedDescription = "The general-store clerk.",
            Birthday = Fenwick.Api.World.WorldCalendar.BirthdayForAge(age),
            OriginatesAsMinor = age < RatingRuleDeriver.AdultAge,
            LoraId = loraId,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        RatingRuleDeriver.Apply(character); // derive the rating rules the gate reads
        db.Characters.Add(character);
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task<Guid> SeedLoraAsync(FenwickDbContext db, bool commercialSafe, string baseModel = "sdxl")
    {
        var id = Guid.NewGuid();
        db.LoraAssets.Add(new LoraAsset
        {
            LoraId = id,
            Source = LoraSource.SelfTrained,
            BaseModel = baseModel,
            FilePath = "loras/mabel.safetensors",
            CommercialSafe = commercialSafe,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        return id;
    }

    [Fact]
    public async Task Adult_NoLora_GeneratesStagesScores_AndIsApprovedBaseModel()
    {
        await using var db = NewDb();
        var sessionId = await SeedSessionAsync(db);
        var characterId = await SeedCharacterAsync(db, age: 68);
        var spy = new SpyGenerationClient();

        var result = await Build(db, spy).RenderPortraitAsync(sessionId, characterId);

        Assert.True(result.Approved);
        Assert.Equal(1, spy.Calls);
        Assert.Equal(RenderPipeline.BaseModel, spy.LastPrompt!.Pipeline);
        Assert.Null(spy.LastPrompt.LoraName);

        var asset = await db.ImageAssets.FirstAsync(a => a.ImageAssetId == result.ImageAssetId);
        Assert.Equal(characterId, asset.CharacterId);
    }

    [Fact]
    public async Task SecondRender_ReusesTheApprovedPortrait_WithoutRegenerating()
    {
        await using var db = NewDb();
        var sessionId = await SeedSessionAsync(db);
        var characterId = await SeedCharacterAsync(db, age: 68);
        var spy = new SpyGenerationClient();
        var service = Build(db, spy);

        var first = await service.RenderPortraitAsync(sessionId, characterId);
        var second = await service.RenderPortraitAsync(sessionId, characterId);

        Assert.Equal(first.ImageAssetId, second.ImageAssetId);
        Assert.Equal(1, spy.Calls); // not regenerated
    }

    [Fact]
    public async Task Minor_IsRefused_AndNeverGenerates()
    {
        await using var db = NewDb();
        var sessionId = await SeedSessionAsync(db);
        var characterId = await SeedCharacterAsync(db, age: 10);
        var spy = new SpyGenerationClient();

        await Assert.ThrowsAsync<RenderRefusedException>(() =>
            Build(db, spy).RenderPortraitAsync(sessionId, characterId));
        Assert.Equal(0, spy.Calls);
    }

    [Fact]
    public async Task AllowedLora_IsUsedWithItsResolvedName()
    {
        await using var db = NewDb();
        var sessionId = await SeedSessionAsync(db, commercial: false);
        var loraId = await SeedLoraAsync(db, commercialSafe: false);
        var characterId = await SeedCharacterAsync(db, age: 68, loraId: loraId);
        var spy = new SpyGenerationClient();

        await Build(db, spy).RenderPortraitAsync(sessionId, characterId);

        Assert.Equal(RenderPipeline.Lora, spy.LastPrompt!.Pipeline);
        Assert.Equal("loras/mabel.safetensors", spy.LastPrompt.LoraName);
    }

    [Fact]
    public async Task CommercialUnsafeLora_InCommercialSession_FallsBackToBaseModel()
    {
        await using var db = NewDb();
        var sessionId = await SeedSessionAsync(db, commercial: true);
        var loraId = await SeedLoraAsync(db, commercialSafe: false);
        var characterId = await SeedCharacterAsync(db, age: 68, loraId: loraId);
        var spy = new SpyGenerationClient();

        await Build(db, spy).RenderPortraitAsync(sessionId, characterId);

        Assert.Equal(RenderPipeline.BaseModel, spy.LastPrompt!.Pipeline);
        Assert.Null(spy.LastPrompt.LoraName);
    }
}
