using Fenwick.Api.Domain;
using Fenwick.Api.Media;

namespace Fenwick.Api.Tests.Media;

public class RenderPolicyTests
{
    private static RenderSubject Person(int? age, bool referenceOnly, bool hasRules = true) =>
        new(CharacterType.Npc, age, referenceOnly, hasRules);

    [Fact]
    public void Location_IsAlwaysRenderable()
    {
        var decision = RenderPolicy.Evaluate(new RenderSubject(CharacterType.Location, null, false, false));
        Assert.True(decision.Allowed);
    }

    [Theory]
    [InlineData(18)]
    [InlineData(54)]
    [InlineData(68)]
    public void ClearedAdult_IsRenderable(int age)
    {
        Assert.True(RenderPolicy.Evaluate(Person(age, referenceOnly: false)).Allowed);
    }

    [Fact]
    public void ReferenceOnlyCharacter_IsRefused()
    {
        Assert.False(RenderPolicy.Evaluate(Person(10, referenceOnly: true)).Allowed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(17)]
    public void Minor_IsRefused_EvenIfNotFlaggedReferenceOnly(int age)
    {
        // Defense in depth: the age check refuses independently of the reference-only flag.
        var decision = RenderPolicy.Evaluate(Person(age, referenceOnly: false));
        Assert.False(decision.Allowed);
    }

    [Fact]
    public void PersonWithUnknownAge_IsRefused()
    {
        Assert.False(RenderPolicy.Evaluate(Person(age: null, referenceOnly: false)).Allowed);
    }

    [Fact]
    public void PersonWithoutDerivedRules_IsRefused()
    {
        Assert.False(RenderPolicy.Evaluate(Person(40, referenceOnly: false, hasRules: false)).Allowed);
    }

    [Fact]
    public void From_MapsAReferenceOnlyMinorToARefusal()
    {
        var alice = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = "Alice",
            CharacterType = CharacterType.Npc,
            LockedDescription = "A ten-year-old.",
            Age = 10,
            RatingRules = new CharacterRatingRules
            {
                CharacterRatingRulesId = Guid.NewGuid(),
                ReferenceOnly = true,
                InteractionFloor = InteractionFloor.G
            }
        };

        Assert.False(RenderPolicy.Evaluate(RenderSubject.From(alice)).Allowed);
    }
}
