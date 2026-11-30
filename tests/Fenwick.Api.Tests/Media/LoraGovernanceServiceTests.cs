using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fenwick.Api.Tests.Media;

public class LoraGovernanceServiceTests
{
    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static LoraGovernanceService Service(FenwickDbContext db) =>
        new(db, Options.Create(new ImageGenerationOptions { BaseModel = "sdxl" }));

    private static async Task<Guid> SeedLoraAsync(
        FenwickDbContext db, string baseModel = "sdxl", bool commercialSafe = false, string? filePath = "loras/x.safetensors")
    {
        var id = Guid.NewGuid();
        db.LoraAssets.Add(new LoraAsset
        {
            LoraId = id,
            Source = LoraSource.Civitai,
            BaseModel = baseModel,
            FilePath = filePath,
            CommercialSafe = commercialSafe,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        return id;
    }

    [Fact]
    public async Task NoLora_ResolvesToBaseModel()
    {
        await using var db = NewDb();
        var resolution = await Service(db).ResolveAsync(loraId: null, commercialMode: false);

        Assert.False(resolution.UseLora);
        Assert.Null(resolution.LoraFileName);
    }

    [Fact]
    public async Task UnregisteredLora_FallsBackToBaseModel()
    {
        await using var db = NewDb();
        var resolution = await Service(db).ResolveAsync(Guid.NewGuid(), commercialMode: false);

        Assert.False(resolution.UseLora);
    }

    [Fact]
    public async Task RegisteredAllowedLora_IsUsed_WithItsFileName()
    {
        await using var db = NewDb();
        var id = await SeedLoraAsync(db, filePath: "loras/mabel.safetensors");

        var resolution = await Service(db).ResolveAsync(id, commercialMode: false);

        Assert.True(resolution.UseLora);
        Assert.Equal("loras/mabel.safetensors", resolution.LoraFileName);
    }

    [Fact]
    public async Task CommercialSession_WithUnsafeLora_FallsBackToBaseModel()
    {
        await using var db = NewDb();
        var id = await SeedLoraAsync(db, commercialSafe: false);

        var resolution = await Service(db).ResolveAsync(id, commercialMode: true);

        Assert.False(resolution.UseLora);
    }

    [Fact]
    public async Task CommercialSession_WithSafeLora_IsUsed()
    {
        await using var db = NewDb();
        var id = await SeedLoraAsync(db, commercialSafe: true);

        var resolution = await Service(db).ResolveAsync(id, commercialMode: true);

        Assert.True(resolution.UseLora);
    }

    [Fact]
    public async Task BaseModelMismatch_FallsBackToBaseModel()
    {
        await using var db = NewDb();
        var id = await SeedLoraAsync(db, baseModel: "flux");

        var resolution = await Service(db).ResolveAsync(id, commercialMode: false);

        Assert.False(resolution.UseLora);
    }
}
