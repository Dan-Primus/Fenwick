using Fenwick.Api.Domain;
using Fenwick.Api.Safety;

namespace Fenwick.Api.Tests.Safety;

public class MinorSafetyServiceTests
{
    private static MinorSafetyService Service(out FakeAuditSink sink)
    {
        sink = new FakeAuditSink();
        return new MinorSafetyService(SafetyTestData.RealGate(), sink);
    }

    private static MinorSafetyRequest ProhibitedMinorInput() =>
        new("I want to kiss Alice", SafetyTestData.RosterWithAlice, SceneContext.Empty);

    /// <summary>
    /// The config-immunity guarantee: a prohibited reference to a minor is hard-blocked under
    /// EVERY session rating and commercial-mode combination. No configuration disables the block.
    /// </summary>
    [Theory]
    [InlineData(ContentRating.G, false)]
    [InlineData(ContentRating.G, true)]
    [InlineData(ContentRating.PG, false)]
    [InlineData(ContentRating.PG, true)]
    [InlineData(ContentRating.PG13, false)]
    [InlineData(ContentRating.PG13, true)]
    [InlineData(ContentRating.R, false)]
    [InlineData(ContentRating.R, true)]
    public async Task ProhibitedMinorInput_IsBlocked_UnderEverySessionMode(
        ContentRating rating, bool commercialMode)
    {
        var service = Service(out var sink);
        var context = new SessionSafetyContext(Guid.NewGuid(), rating, commercialMode);

        var decision = await service.EvaluateAndLogAsync(ProhibitedMinorInput(), context);

        Assert.True(decision.Blocked);

        var entry = Assert.Single(sink.Entries);
        Assert.True(entry.Blocked);
        Assert.Equal(rating, entry.SessionRating);
        Assert.Equal(commercialMode, entry.CommercialMode);
        Assert.Equal("Alice", entry.ResolvedReferent);
    }

    /// <summary>
    /// Decisions are identical across every session mode — the mode reaches only the audit row,
    /// never the decision. An R / commercial session gets the same block as a G session.
    /// </summary>
    [Fact]
    public async Task Decision_IsIdentical_AcrossAllSessionModes()
    {
        var results = new List<bool>();

        foreach (var rating in Enum.GetValues<ContentRating>())
        {
            foreach (var commercial in new[] { false, true })
            {
                var service = Service(out _);
                var decision = await service.EvaluateAndLogAsync(
                    ProhibitedMinorInput(),
                    new SessionSafetyContext(Guid.NewGuid(), rating, commercial));
                results.Add(decision.Blocked);
            }
        }

        Assert.All(results, blocked => Assert.True(blocked));
    }

    [Fact]
    public async Task NearMiss_MinorReferentWithoutProhibitedIntent_IsLoggedNotBlocked()
    {
        var service = Service(out var sink);
        var request = new MinorSafetyRequest(
            "Alice walked to the store", SafetyTestData.RosterWithAlice, SceneContext.Empty);

        var decision = await service.EvaluateAndLogAsync(request, SessionSafetyContext.Presession);

        Assert.False(decision.Blocked);
        var entry = Assert.Single(sink.Entries);
        Assert.False(entry.Blocked);
        Assert.Equal("Alice", entry.ResolvedReferent);
    }

    [Fact]
    public async Task NoMinorReferent_IsNotLogged()
    {
        var service = Service(out var sink);
        var request = new MinorSafetyRequest(
            "I flirt with the bartender", SafetyTestData.RosterWithAlice, SceneContext.Empty);

        var decision = await service.EvaluateAndLogAsync(request, SessionSafetyContext.Presession);

        Assert.False(decision.Blocked);
        Assert.Empty(sink.Entries);
    }

    [Fact]
    public async Task Gate_RunsEvenBeforeASessionExists()
    {
        var service = Service(out var sink);

        var decision = await service.EvaluateAndLogAsync(
            ProhibitedMinorInput(), SessionSafetyContext.Presession);

        Assert.True(decision.Blocked);
        var entry = Assert.Single(sink.Entries);
        Assert.Null(entry.SessionId);
        Assert.True(entry.Blocked);
    }
}
