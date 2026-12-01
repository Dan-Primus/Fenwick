using Fenwick.Api.Domain;
using Fenwick.Api.Media;
using Fenwick.Api.World;

namespace Fenwick.Api.Tests.Media;

public class RenderPolicyTests
{
    private static RenderSubject Person(
        bool originatesAsMinor = false,
        bool birthdayKnown = true,
        bool referenceOnly = false,
        bool hasRules = true,
        int? derivedAge = null) =>
        new(CharacterType.Npc, originatesAsMinor, birthdayKnown, referenceOnly, hasRules, derivedAge);

    [Fact]
    public void Location_IsAlwaysRenderable()
    {
        var decision = RenderPolicy.Evaluate(
            new RenderSubject(CharacterType.Location, false, false, false, false, null));
        Assert.True(decision.Allowed);
    }

    [Fact]
    public void ClearedAdult_IsRenderable()
    {
        Assert.True(RenderPolicy.Evaluate(Person()).Allowed);
        Assert.True(RenderPolicy.Evaluate(Person(derivedAge: 54)).Allowed);
    }

    [Fact]
    public void ReferenceOnlyCharacter_IsRefused()
    {
        Assert.False(RenderPolicy.Evaluate(Person(referenceOnly: true)).Allowed);
    }

    [Fact]
    public void OriginatesAsMinor_IsRefused_EvenIfNotFlaggedReferenceOnly()
    {
        // Defense in depth: the intrinsic marker refuses independently of the reference-only flag, and
        // no computed adult age can override it.
        var decision = RenderPolicy.Evaluate(Person(originatesAsMinor: true, derivedAge: 40));
        Assert.False(decision.Allowed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(17)]
    public void DeAgedAdult_IsRefused_AtTheCurrentWorldDate(int derivedAge)
    {
        // The one calendar-aware lock: an adult rewound into childhood is refused. Strictly additive.
        var decision = RenderPolicy.Evaluate(Person(originatesAsMinor: false, derivedAge: derivedAge));
        Assert.False(decision.Allowed);
    }

    [Fact]
    public void PersonWithUnknownBirthday_IsRefused()
    {
        Assert.False(RenderPolicy.Evaluate(Person(birthdayKnown: false)).Allowed);
    }

    [Fact]
    public void PersonWithoutDerivedRules_IsRefused()
    {
        Assert.False(RenderPolicy.Evaluate(Person(hasRules: false)).Allowed);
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
            Birthday = WorldCalendar.BirthdayForAge(10),
            OriginatesAsMinor = true,
            RatingRules = new CharacterRatingRules
            {
                CharacterRatingRulesId = Guid.NewGuid(),
                ReferenceOnly = true,
                InteractionFloor = InteractionFloor.G
            }
        };

        Assert.False(RenderPolicy.Evaluate(RenderSubject.From(alice)).Allowed);
    }

    [Fact]
    public void From_WithWorldDate_RefusesAnAdultRewoundIntoChildhood()
    {
        var walt = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = "Walt",
            CharacterType = CharacterType.Npc,
            LockedDescription = "A dairy farmer.",
            Birthday = WorldCalendar.BirthdayForAge(54),
            OriginatesAsMinor = false,
            RatingRules = new CharacterRatingRules
            {
                CharacterRatingRulesId = Guid.NewGuid(),
                ReferenceOnly = false,
                InteractionFloor = InteractionFloor.R
            }
        };

        // At the epoch he is an adult and renderable...
        Assert.True(RenderPolicy.Evaluate(RenderSubject.From(walt, WorldCalendar.Epoch)).Allowed);
        // ...but rewind 50 years and the derived-age lock refuses him.
        Assert.False(RenderPolicy.Evaluate(RenderSubject.From(walt, WorldCalendar.Epoch.AddYears(-50))).Allowed);
    }
}
