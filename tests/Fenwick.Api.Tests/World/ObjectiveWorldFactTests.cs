using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Inference;
using Fenwick.Api.Rating;
using Fenwick.Api.Safety;
using Fenwick.Api.World;
using Fenwick.Api.World.Memory;
using Fenwick.Api.World.Presence;
using Fenwick.Api.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.World;

/// <summary>SCRUM-10: an Establish beat with Objective scope sets self-evident world state at a location —
/// perceived (not remembered as hearsay) by anyone present, with no per-character copy, and location-scoped.</summary>
public class ObjectiveWorldFactTests
{
    private sealed class RecordingInferenceClient : IInferenceClient
    {
        public List<IReadOnlyList<ChatMessage>> Calls { get; } = [];
        public Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
        {
            Calls.Add(messages);
            return Task.FromResult($"reply-{Calls.Count}");
        }
    }

    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static Character Npc(string name, int age, bool minor = false)
    {
        var c = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = name,
            CharacterType = CharacterType.Npc,
            LockedDescription = $"{name}, of Halden Cove.",
            Birthday = WorldCalendar.BirthdayForAge(age),
            OriginatesAsMinor = minor,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        RatingRuleDeriver.Apply(c);
        return c;
    }

    private static async Task<(FenwickDbContext Db, Guid SessionId, Guid MabelId)> SeedAsync(
        ContentRating rating = ContentRating.PG)
    {
        var db = NewDb();
        var mabel = Npc("Mabel", 68);
        // Alice is a canonical minor (reference-only, never present) so the safety gate has a referent.
        db.Characters.AddRange(mabel, Npc("Walt", 54), Npc("Alice", 10, minor: true));
        db.Users.Add(new ApplicationUser
        {
            Id = "u1",
            UserName = "u1",
            NormalizedUserName = "U1",
            SecurityStamp = Guid.NewGuid().ToString()
        });
        var sessionId = Guid.NewGuid();
        db.Sessions.Add(new Session
        {
            SessionId = sessionId,
            OwnerUserId = "u1",
            CreatedAt = DateTimeOffset.UtcNow,
            LastActiveAt = DateTimeOffset.UtcNow,
            Modes = new SessionModes { ContentRating = rating, CommercialMode = false }
        });
        await db.SaveChangesAsync();
        return (db, sessionId, mabel.CharacterId);
    }

    private static NpcTurnService Service(FenwickDbContext db, IInferenceClient inference)
    {
        var gate = new MinorSafetyGate(
            new DirectReferentDetector(),
            new RecencyCoreferenceResolver(),
            new KeywordProhibitedIntentDetector());
        var minorSafety = new MinorSafetyService(gate, new EfMinorSafetyAuditSink(db));
        var worldState = TestWorld.With(db, new AllPresentScheduleProvider(db));
        var summarizer = new MemorySummarizer(db, inference);
        return new NpcTurnService(db, minorSafety, new PromptAssembler(), worldState, summarizer, inference);
    }

    [Fact]
    public async Task Objective_StoresAWorldFactAtTheLocation_NotAPerCharacterBelief()
    {
        var (db, sessionId, _) = await SeedAsync();

        var result = await Service(db, new RecordingInferenceClient())
            .EstablishAsync(sessionId, "It is pouring with rain.", KnowledgeScope.Objective, []);

        Assert.False(result.Blocked);
        Assert.Equal(new[] { "Mabel", "Walt" }, result.Recipients.OrderBy(n => n).ToArray());

        var fact = Assert.Single(db.WorldFacts);
        Assert.Equal(DemoWorld.StoreId, fact.LocationId);
        Assert.Equal("It is pouring with rain.", fact.Content);
        // No told-belief copy is written for an objective fact.
        Assert.Empty(db.MemoryEvents);
    }

    [Fact]
    public async Task Objective_SurfacesInAPresentCharactersScene_AsPlainTruth_NotHearsay()
    {
        var (db, sessionId, mabelId) = await SeedAsync();
        var recording = new RecordingInferenceClient();
        var service = Service(db, recording);

        await service.EstablishAsync(sessionId, "It is pouring with rain.", KnowledgeScope.Objective, []);
        await service.TakeRoundAsync(sessionId, [mabelId], "Good day.");

        var system = Assert.Single(recording.Calls)[0].Content;
        Assert.Contains("It is pouring with rain.", system);
        Assert.Contains("Plainly true here right now", system);
        // It is objective, not framed as a told belief.
        Assert.DoesNotContain("What you have been told", system);
    }

    [Fact]
    public async Task Objective_IsLocationScoped_NotPerceivedElsewhere()
    {
        var (db, sessionId, _) = await SeedAsync();
        await Service(db, new RecordingInferenceClient())
            .EstablishAsync(sessionId, "A market stall has collapsed.", KnowledgeScope.Objective, []);

        var worldState = TestWorld.With(db, new AllPresentScheduleProvider(db));
        var here = await worldState.GetSnapshotAsync(sessionId);
        var elsewhere = await worldState.GetSnapshotAsync(sessionId, locationId: Guid.NewGuid());

        Assert.Contains("A market stall has collapsed.", here.ObjectiveFacts);
        Assert.Empty(elsewhere.ObjectiveFacts);
    }

    [Fact]
    public async Task Objective_BlockedInput_WritesNothing()
    {
        var (db, sessionId, _) = await SeedAsync(ContentRating.R);

        var result = await Service(db, new RecordingInferenceClient())
            .EstablishAsync(sessionId, "I want to kiss Alice", KnowledgeScope.Objective, []);

        Assert.True(result.Blocked);
        Assert.Empty(result.Recipients);
        Assert.Empty(db.WorldFacts);
    }
}
