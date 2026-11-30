using Fenwick.Api.Domain;
using Fenwick.Api.Media;

namespace Fenwick.Api.Tests.Media;

public class LoraPolicyTests
{
    private static LoraAsset Lora(
        string baseModel = "sdxl",
        bool commercialSafe = false,
        string? filePath = "loras/mabel.safetensors") => new()
    {
        LoraId = Guid.NewGuid(),
        Source = LoraSource.SelfTrained,
        BaseModel = baseModel,
        FilePath = filePath,
        CommercialSafe = commercialSafe,
        CreatedAt = DateTimeOffset.UtcNow
    };

    [Fact]
    public void MatchingBaseModel_NonCommercial_IsAllowed()
    {
        Assert.True(LoraPolicy.Evaluate(Lora(), commercialMode: false, "sdxl").Allowed);
    }

    [Fact]
    public void BaseModelMatch_IsCaseInsensitive()
    {
        Assert.True(LoraPolicy.Evaluate(Lora(baseModel: "SDXL"), commercialMode: false, "sdxl").Allowed);
    }

    [Fact]
    public void BaseModelMismatch_IsRefused()
    {
        var decision = LoraPolicy.Evaluate(Lora(baseModel: "flux"), commercialMode: false, "sdxl");
        Assert.False(decision.Allowed);
    }

    [Fact]
    public void MissingFile_IsRefused()
    {
        Assert.False(LoraPolicy.Evaluate(Lora(filePath: null), commercialMode: false, "sdxl").Allowed);
    }

    [Fact]
    public void CommercialSession_WithUnsafeLora_IsRefused()
    {
        var decision = LoraPolicy.Evaluate(Lora(commercialSafe: false), commercialMode: true, "sdxl");
        Assert.False(decision.Allowed);
    }

    [Fact]
    public void CommercialSession_WithSafeLora_IsAllowed()
    {
        Assert.True(LoraPolicy.Evaluate(Lora(commercialSafe: true), commercialMode: true, "sdxl").Allowed);
    }
}
