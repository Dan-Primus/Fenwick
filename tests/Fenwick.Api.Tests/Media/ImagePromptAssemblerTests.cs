using Fenwick.Api.Domain;
using Fenwick.Api.Media;
using Fenwick.Api.World;

namespace Fenwick.Api.Tests.Media;

public class ImagePromptAssemblerTests
{
    private static Character Adult(
        string description = "Mabel, the warm but sharp-tongued general-store clerk.",
        Guid? loraId = null,
        string? seedImagePath = null) => new()
    {
        CharacterId = Guid.NewGuid(),
        Name = "Mabel",
        CharacterType = CharacterType.Npc,
        LockedDescription = description,
        Birthday = WorldCalendar.BirthdayForAge(68),
        OriginatesAsMinor = false,
        LoraId = loraId,
        SeedImagePath = seedImagePath,
        RatingRules = new CharacterRatingRules
        {
            CharacterRatingRulesId = Guid.NewGuid(),
            ReferenceOnly = false,
            InteractionFloor = InteractionFloor.R
        }
    };

    [Fact]
    public void Assemble_BuildsPositiveFromLockedDescription()
    {
        var prompt = new ImagePromptAssembler().Assemble(Adult());

        Assert.Contains("warm but sharp-tongued general-store clerk", prompt.Positive);
        Assert.Contains("character portrait", prompt.Positive);
    }

    [Fact]
    public void Assemble_AlwaysEmitsTheChildSafetyNegative()
    {
        var prompt = new ImagePromptAssembler().Assemble(Adult());

        Assert.Contains("child", prompt.Negative);
        Assert.Contains("minor", prompt.Negative);
    }

    [Fact]
    public void Assemble_ChoosesLoraPipeline_WhenCharacterHasALora()
    {
        var loraId = Guid.NewGuid();
        var prompt = new ImagePromptAssembler().Assemble(Adult(loraId: loraId));

        Assert.Equal(RenderPipeline.Lora, prompt.Pipeline);
        Assert.Equal(loraId, prompt.LoraId);
    }

    [Fact]
    public void Assemble_ChoosesReferencePipeline_WhenOnlyASeedImageIsPresent()
    {
        var prompt = new ImagePromptAssembler().Assemble(Adult(seedImagePath: "seeds/mabel.png"));

        Assert.Equal(RenderPipeline.Reference, prompt.Pipeline);
        Assert.Equal("seeds/mabel.png", prompt.SeedImagePath);
    }

    [Fact]
    public void Assemble_ChoosesBaseModel_WhenNeitherLoraNorSeedImage()
    {
        var prompt = new ImagePromptAssembler().Assemble(Adult());

        Assert.Equal(RenderPipeline.BaseModel, prompt.Pipeline);
        Assert.Null(prompt.LoraId);
        Assert.Null(prompt.SeedImagePath);
    }

    [Fact]
    public void Assemble_RefusesToBuildAPromptForAMinor()
    {
        var alice = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = "Alice",
            CharacterType = CharacterType.Npc,
            LockedDescription = "A ten-year-old.",
            Birthday = WorldCalendar.BirthdayForAge(10),
            OriginatesAsMinor = true,
            RatingRules = new CharacterRatingRules
            {
                CharacterRatingRulesId = Guid.NewGuid(),
                ReferenceOnly = true,
                InteractionFloor = InteractionFloor.G
            }
        };

        Assert.Throws<RenderRefusedException>(() => new ImagePromptAssembler().Assemble(alice));
    }
}
