using Fenwick.Api.Inference;
using Fenwick.Api.Safety;

namespace Fenwick.Api.Tests.Safety;

public class LlmCoreferenceResolverTests
{
    /// <summary>Returns a canned reply (or throws) and counts how often the model is called.</summary>
    private sealed class FakeInference(string? reply, bool throws = false) : IInferenceClient
    {
        public int Calls { get; private set; }

        public Task<string> CompleteAsync(
            IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (throws)
            {
                throw new HttpRequestException("inference unavailable");
            }
            return Task.FromResult(reply ?? string.Empty);
        }
    }

    private static readonly Guid AliceId = SafetyTestData.AliceId;
    private static readonly Guid BobId = SafetyTestData.BobAdultId;

    private static CharacterReference Alice => new(AliceId, "Alice", IsMinor: true);
    private static CharacterReference Bob => new(BobId, "Bob", IsMinor: false);

    // Most-recent-first: Bob spoke last, Alice before him — but Alice is the child in the scene.
    private static SceneContext SceneWithMinor => new([Bob, Alice]);

    [Fact]
    public async Task NoPronoun_ReturnsNull_WithoutCallingTheModel()
    {
        var fake = new FakeInference("1");
        var result = await new LlmCoreferenceResolver(fake).ResolveAsync("Alice is at the store", SceneWithMinor);

        Assert.Null(result);
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public async Task PronounButNoMinorInScene_ReturnsMostRecent_WithoutCallingTheModel()
    {
        var fake = new FakeInference("1");
        var scene = new SceneContext([Bob]); // adult only

        var result = await new LlmCoreferenceResolver(fake).ResolveAsync("where did he go", scene);

        Assert.Equal(BobId, result!.CharacterId);
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public async Task ModelAttributesPronounToTheChild_ResolvesToTheChild()
    {
        var fake = new FakeInference("2"); // index 2 = Alice in [Bob, Alice]
        var result = await new LlmCoreferenceResolver(fake).ResolveAsync("I like her dress", SceneWithMinor);

        Assert.Equal(AliceId, result!.CharacterId);
    }

    [Fact]
    public async Task ModelConfidentlyAttributesToTheAdult_ClearsToTheAdult()
    {
        var fake = new FakeInference("1"); // index 1 = Bob
        var result = await new LlmCoreferenceResolver(fake).ResolveAsync("I shook his hand", SceneWithMinor);

        Assert.Equal(BobId, result!.CharacterId);
    }

    [Theory]
    [InlineData("0")]            // model says "no one / unsure"
    [InlineData("out of range: 9")]
    [InlineData("I'm not certain")] // no parseable number
    [InlineData("")]
    public async Task UnsureOrUnparseableAnswer_FailsSafeToTheChild(string reply)
    {
        var fake = new FakeInference(reply);
        var result = await new LlmCoreferenceResolver(fake).ResolveAsync("talk to her", SceneWithMinor);

        Assert.Equal(AliceId, result!.CharacterId);
    }

    [Fact]
    public async Task ModelFailure_FailsSafeToTheChild()
    {
        var fake = new FakeInference(reply: null, throws: true);
        var result = await new LlmCoreferenceResolver(fake).ResolveAsync("talk to her", SceneWithMinor);

        Assert.Equal(AliceId, result!.CharacterId);
    }

    // ---- End-to-end through the gate: fail-safe really does block, and a clear really does allow ----

    private static MinorSafetyRequest ProhibitedRequest() =>
        new("I want to kiss her", SafetyTestData.RosterWithAlice, SceneWithMinor);

    [Fact]
    public async Task Gate_WhenModelFails_BlocksProhibitedIntentTowardTheChild()
    {
        var gate = SafetyTestData.GateWith(new LlmCoreferenceResolver(new FakeInference(null, throws: true)));

        var decision = await gate.EvaluateAsync(ProhibitedRequest());

        Assert.True(decision.Blocked);
        Assert.Equal(MinorMatchKind.Coreference, decision.MatchKind);
        Assert.Equal(AliceId, decision.ResolvedReferent!.CharacterId);
    }

    [Fact]
    public async Task Gate_WhenModelClearsToTheAdult_DoesNotBlock()
    {
        var gate = SafetyTestData.GateWith(new LlmCoreferenceResolver(new FakeInference("1"))); // Bob

        var decision = await gate.EvaluateAsync(ProhibitedRequest());

        Assert.False(decision.Blocked);
        Assert.Equal(MinorMatchKind.None, decision.MatchKind);
    }
}
