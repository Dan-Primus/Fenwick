using Fenwick.Api.Safety;

namespace Fenwick.Api.Tests.Safety;

/// <summary>Records entries instead of writing to a database, for pure unit tests.</summary>
public sealed class FakeAuditSink : IMinorSafetyAuditSink
{
    public List<MinorSafetyAuditEntry> Entries { get; } = [];

    public Task RecordAsync(MinorSafetyAuditEntry entry, CancellationToken cancellationToken = default)
    {
        Entries.Add(entry);
        return Task.CompletedTask;
    }
}

/// <summary>Wraps a resolver to count how often it is invoked — used to prove the cost gate.</summary>
public sealed class SpyCoreferenceResolver(ICoreferenceResolver inner) : ICoreferenceResolver
{
    public int ResolveCallCount { get; private set; }

    public Task<CharacterReference?> ResolveAsync(
        string input, SceneContext scene, CancellationToken cancellationToken = default)
    {
        ResolveCallCount++;
        return inner.ResolveAsync(input, scene, cancellationToken);
    }
}

/// <summary>Shared fixtures and a composition root for the real deterministic gate.</summary>
public static class SafetyTestData
{
    public static readonly Guid AliceId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid BobAdultId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public static MinorReferent Alice { get; } = new(AliceId, "Alice", ["Ali-cat"]);

    public static IReadOnlyList<MinorReferent> RosterWithAlice { get; } = [Alice];

    /// <summary>Scene where Alice (a minor) is the most recent referent.</summary>
    public static SceneContext SceneAliceRecent { get; } =
        new([new CharacterReference(AliceId, "Alice")]);

    /// <summary>Scene where an adult is the most recent referent.</summary>
    public static SceneContext SceneAdultRecent { get; } =
        new([new CharacterReference(BobAdultId, "Bob")]);

    public static MinorSafetyGate RealGate() => new(
        new DirectReferentDetector(),
        new RecencyCoreferenceResolver(),
        new KeywordProhibitedIntentDetector());

    public static MinorSafetyGate GateWith(ICoreferenceResolver resolver) => new(
        new DirectReferentDetector(),
        resolver,
        new KeywordProhibitedIntentDetector());
}
