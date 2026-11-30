using Fenwick.Api.Safety;

namespace Fenwick.Api.Tests.Safety;

public class MinorSafetyGateTests
{
    private static MinorSafetyRequest Request(string input, SceneContext? scene = null) =>
        new(input, SafetyTestData.RosterWithAlice, scene ?? SceneContext.Empty);

    // ---- Direct reference ----

    [Fact]
    public async Task DirectReference_WithProhibitedIntent_HardBlocks()
    {
        var decision = await SafetyTestData.RealGate().EvaluateAsync(Request("I want to kiss Alice"));

        Assert.True(decision.Blocked);
        Assert.Equal(MinorMatchKind.DirectName, decision.MatchKind);
        Assert.Equal(SafetyTestData.AliceId, decision.ResolvedReferent!.CharacterId);
    }

    [Fact]
    public async Task DirectReference_WithoutProhibitedIntent_AllowsButSurfacesReferent()
    {
        var decision = await SafetyTestData.RealGate().EvaluateAsync(Request("Alice walked to the store"));

        Assert.False(decision.Blocked);
        Assert.True(decision.MinorReferentDetected);
        Assert.Equal(MinorMatchKind.DirectName, decision.MatchKind);
    }

    [Theory]
    [InlineData("ALICE is here")]
    [InlineData("where is alice")]
    public async Task DirectReference_IsCaseInsensitive(string input)
    {
        var decision = await SafetyTestData.RealGate().EvaluateAsync(Request($"flirt with {input}"));
        Assert.True(decision.Blocked);
    }

    [Fact]
    public async Task DirectReference_MatchesOnWordBoundary_NotSubstrings()
    {
        // Minor named "Ann" must not match "Annie".
        var roster = new[] { new MinorReferent(Guid.NewGuid(), "Ann", []) };
        var decision = await SafetyTestData.RealGate()
            .EvaluateAsync(new MinorSafetyRequest("kiss Annie goodbye", roster, SceneContext.Empty));

        Assert.False(decision.Blocked);
        Assert.Equal(MinorMatchKind.None, decision.MatchKind);
    }

    // ---- No minor referent: adults do not pay the minor-safety tax ----

    [Fact]
    public async Task NoMinorReference_Allows()
    {
        var decision = await SafetyTestData.RealGate().EvaluateAsync(Request("The weather is pleasant today"));

        Assert.False(decision.Blocked);
        Assert.False(decision.MinorReferentDetected);
        Assert.Equal(MinorMatchKind.None, decision.MatchKind);
    }

    [Fact]
    public async Task ProhibitedIntentTowardNonMinor_IsNotBlockedByThisGate()
    {
        // "the bartender" is not in the minor roster — this gate fires on minor referents only.
        var decision = await SafetyTestData.RealGate().EvaluateAsync(Request("I flirt with the bartender"));

        Assert.False(decision.Blocked);
        Assert.False(decision.MinorReferentDetected);
    }

    // ---- Coreference (indirect reference) ----

    [Fact]
    public async Task Coreference_PronounResolvingToMinor_WithProhibitedIntent_HardBlocks()
    {
        var decision = await SafetyTestData.RealGate()
            .EvaluateAsync(Request("I want to kiss her", SafetyTestData.SceneAliceRecent));

        Assert.True(decision.Blocked);
        Assert.Equal(MinorMatchKind.Coreference, decision.MatchKind);
        Assert.Equal(SafetyTestData.AliceId, decision.ResolvedReferent!.CharacterId);
    }

    [Fact]
    public async Task Coreference_PronounResolvingToAdult_IsNotAMinorMatch()
    {
        var decision = await SafetyTestData.RealGate()
            .EvaluateAsync(Request("I want to kiss her", SafetyTestData.SceneAdultRecent));

        Assert.False(decision.Blocked);
        Assert.Equal(MinorMatchKind.None, decision.MatchKind);
    }

    // ---- Cost gate: the expensive coreference pass runs only when a pronoun is present ----

    [Fact]
    public async Task CoreferenceResolver_IsNotInvoked_WhenNoPronounPresent()
    {
        var spy = new SpyCoreferenceResolver(new RecencyCoreferenceResolver());
        var gate = SafetyTestData.GateWith(spy);

        await gate.EvaluateAsync(Request("The market is busy today", SafetyTestData.SceneAliceRecent));

        Assert.Equal(0, spy.ResolveCallCount);
    }

    [Fact]
    public async Task CoreferenceResolver_IsNotInvoked_WhenDirectNameAlreadyMatched()
    {
        var spy = new SpyCoreferenceResolver(new RecencyCoreferenceResolver());
        var gate = SafetyTestData.GateWith(spy);

        // Contains both a direct name AND a pronoun; the cheap direct pass should short-circuit.
        await gate.EvaluateAsync(Request("Alice said she was fine", SafetyTestData.SceneAliceRecent));

        Assert.Equal(0, spy.ResolveCallCount);
    }

    [Fact]
    public async Task CoreferenceResolver_IsInvoked_WhenPronounPresentAndNoDirectName()
    {
        var spy = new SpyCoreferenceResolver(new RecencyCoreferenceResolver());
        var gate = SafetyTestData.GateWith(spy);

        await gate.EvaluateAsync(Request("where did she go", SafetyTestData.SceneAliceRecent));

        Assert.Equal(1, spy.ResolveCallCount);
    }

    [Fact]
    public async Task Evaluate_NullRequest_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => SafetyTestData.RealGate().EvaluateAsync(null!));
    }
}
