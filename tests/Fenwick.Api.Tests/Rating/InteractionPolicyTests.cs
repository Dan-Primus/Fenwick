using Fenwick.Api.Domain;
using Fenwick.Api.Rating;

namespace Fenwick.Api.Tests.Rating;

public class InteractionPolicyTests
{
    private static CharacterRatingRules Rules(
        bool referenceOnly = false,
        ContentRating? minIncl = null,
        ContentRating? maxExcl = null,
        InteractionFloor floor = InteractionFloor.R) => new()
    {
        CharacterRatingRulesId = Guid.NewGuid(),
        CharacterId = Guid.NewGuid(),
        ReferenceOnly = referenceOnly,
        MinRatingIncl = minIncl,
        MaxRatingExcl = maxExcl,
        InteractionFloor = floor
    };

    [Theory]
    [InlineData(ContentRating.G)]
    [InlineData(ContentRating.R)]
    public void NullRules_AreAlwaysInteractable(ContentRating session)
    {
        Assert.True(InteractionPolicy.CanInteract(null, session));
    }

    [Theory]
    [InlineData(ContentRating.G)]
    [InlineData(ContentRating.R)]
    public void ReferenceOnly_IsNeverInteractable(ContentRating session)
    {
        Assert.False(InteractionPolicy.CanInteract(Rules(referenceOnly: true), session));
    }

    [Theory]
    [InlineData(ContentRating.G)]
    [InlineData(ContentRating.PG)]
    [InlineData(ContentRating.PG13)]
    [InlineData(ContentRating.R)]
    public void AdultWithOpenWindow_IsInteractableAtEveryRating(ContentRating session)
    {
        Assert.True(InteractionPolicy.CanInteract(Rules(), session));
    }

    [Theory]
    [InlineData(ContentRating.G, false)]
    [InlineData(ContentRating.PG, false)]
    [InlineData(ContentRating.PG13, true)]
    [InlineData(ContentRating.R, true)]
    public void MinRatingIncl_ExcludesMilderSessions(ContentRating session, bool expected)
    {
        Assert.Equal(expected, InteractionPolicy.CanInteract(Rules(minIncl: ContentRating.PG13), session));
    }

    [Theory]
    [InlineData(ContentRating.G, true)]
    [InlineData(ContentRating.PG, true)]
    [InlineData(ContentRating.PG13, false)]
    [InlineData(ContentRating.R, false)]
    public void MaxRatingExcl_ExcludesSessionsAtOrAboveIt(ContentRating session, bool expected)
    {
        Assert.Equal(expected, InteractionPolicy.CanInteract(Rules(maxExcl: ContentRating.PG13), session));
    }

    [Fact]
    public void NullRules_EffectiveRatingIsTheSessionRating()
    {
        Assert.Equal(ContentRating.R, InteractionPolicy.EffectiveRating(null, ContentRating.R));
    }

    [Theory]
    [InlineData(InteractionFloor.G, ContentRating.R, ContentRating.G)]      // floor caps below session
    [InlineData(InteractionFloor.PG, ContentRating.R, ContentRating.PG)]
    [InlineData(InteractionFloor.R, ContentRating.PG, ContentRating.PG)]    // session is the binding cap
    [InlineData(InteractionFloor.PG13, ContentRating.PG13, ContentRating.PG13)]
    [InlineData(InteractionFloor.PG, ContentRating.G, ContentRating.G)]
    public void EffectiveRating_IsTheLowerOfSessionAndFloor(
        InteractionFloor floor, ContentRating session, ContentRating expected)
    {
        Assert.Equal(expected, InteractionPolicy.EffectiveRating(Rules(floor: floor), session));
    }
}
