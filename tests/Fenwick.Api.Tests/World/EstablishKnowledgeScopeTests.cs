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

/// <summary>SCRUM-9: an Establish beat is written as a Kind=Fact belief to a chosen scope — only the
/// addressed character, or everyone present — and surfaces in those characters' prompts, never others'.</summary>
public class EstablishKnowledgeScopeTests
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

    /// <summary>Schedules only the given characters present at the demo store, every period — so a test
    /// can make one character present and another absent.</summary>
    private sealed class PresentIdsScheduleProvider(IEnumerable<Guid> ids) : IScheduleProvider
    {
        private readonly List<Guid> _ids = ids.ToList();
        public Task<IReadOnlyList<ScheduleEntry>> GetSchedulesAsync(CancellationToken cancellationToken = default)
        {
            var periods = new[] { TimeOfDay.Morning, TimeOfDay.Afternoon, TimeOfDay.Evening, TimeOfDay.Night };
            IReadOnlyList<ScheduleEntry> entries = _ids
                .SelectMany(id => periods.Select(p => new ScheduleEntry(id, DemoWorld.StoreId, p, 1.0)))
                .ToList();
            return Task.FromResult(entries);
        }
    }

    private static FenwickDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static Character Npc(string name, int age)
    {
        var c = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = name,
            CharacterType = CharacterType.Npc,
            LockedDescription = $"{name}, of Halden Cove.",
            Birthday = WorldCalendar.BirthdayForAge(age),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        RatingRuleDeriver.Apply(c);
        return c;
    }

    private static async Task<(FenwickDbContext Db, Guid SessionId, Guid MabelId, Guid WaltId)> SeedAsync()
    {
        var db = NewDb();
        var mabel = Npc("Mabel", 68);
        var walt = Npc("Walt", 54);
        db.Characters.AddRange(mabel, walt);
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
            Modes = new SessionModes { ContentRating = ContentRating.PG, CommercialMode = false }
        });
        await db.SaveChangesAsync();
        return (db, sessionId, mabel.CharacterId, walt.CharacterId);
    }

    private static NpcTurnService Service(FenwickDbContext db, IInferenceClient inference, IScheduleProvider schedules)
    {
        var gate = new MinorSafetyGate(
            new DirectReferentDetector(),
            new RecencyCoreferenceResolver(),
            new KeywordProhibitedIntentDetector());
        var minorSafety = new MinorSafetyService(gate, new EfMinorSafetyAuditSink(db));
        var worldState = TestWorld.With(db, schedules);
        var summarizer = new MemorySummarizer(db, inference);
        return new NpcTurnService(db, minorSafety, new PromptAssembler(), worldState, summarizer, inference);
    }

    [Fact]
    public async Task ThisCharacter_WritesFactForTheAddressedCharacterOnly()
    {
        var (db, sessionId, mabelId, waltId) = await SeedAsync();
        var service = Service(db, new RecordingInferenceClient(), new PresentIdsScheduleProvider([mabelId, waltId]));

        var result = await service.EstablishAsync(
            sessionId, "The harvest fair is cancelled this year.", KnowledgeScope.ThisCharacter, [mabelId]);

        Assert.Equal(new[] { "Mabel" }, result.Recipients);
        Assert.Equal(1, db.MemoryEvents.Count(m => m.Kind == MemoryKind.Fact));
        Assert.Equal(1, db.MemoryEvents.Count(m => m.CharacterId == mabelId && m.Kind == MemoryKind.Fact));
        Assert.Equal(0, db.MemoryEvents.Count(m => m.CharacterId == waltId));
    }

    [Fact]
    public async Task EveryonePresent_WritesOneFactPerPresentCharacter_NotToAbsentOnes()
    {
        var (db, sessionId, mabelId, waltId) = await SeedAsync();
        // Only Mabel is present; Walt is elsewhere.
        var service = Service(db, new RecordingInferenceClient(), new PresentIdsScheduleProvider([mabelId]));

        var result = await service.EstablishAsync(
            sessionId, "A storm is coming.", KnowledgeScope.EveryonePresent, []);

        Assert.Equal(new[] { "Mabel" }, result.Recipients);
        Assert.Equal(1, db.MemoryEvents.Count(m => m.CharacterId == mabelId && m.Kind == MemoryKind.Fact));
        Assert.Equal(0, db.MemoryEvents.Count(m => m.CharacterId == waltId));
    }

    [Fact]
    public async Task EstablishedBelief_SurfacesInRecipientPrompt_ButNotInANonRecipients()
    {
        var (db, sessionId, mabelId, waltId) = await SeedAsync();
        var recording = new RecordingInferenceClient();
        var service = Service(db, recording, new PresentIdsScheduleProvider([mabelId, waltId]));

        // Only Mabel is told.
        await service.EstablishAsync(sessionId, "The old bridge is out.", KnowledgeScope.ThisCharacter, [mabelId]);

        // Both answer a later line; Mabel's prompt should carry the belief, Walt's should not.
        await service.TakeRoundAsync(sessionId, [mabelId, waltId], "Morning, both of you.");

        Assert.Equal(2, recording.Calls.Count);
        var mabelSystem = recording.Calls[0][0].Content;
        var waltSystem = recording.Calls[1][0].Content;

        Assert.Contains("The old bridge is out.", mabelSystem);
        Assert.DoesNotContain("The old bridge is out.", waltSystem);
    }

    [Fact]
    public async Task EstablishedBelief_IsNotFoldedIntoTheConversationTranscriptOrReplies()
    {
        var (db, sessionId, mabelId, waltId) = await SeedAsync();
        var service = Service(db, new RecordingInferenceClient(), new PresentIdsScheduleProvider([mabelId, waltId]));

        await service.EstablishAsync(sessionId, "It is market day.", KnowledgeScope.EveryonePresent, []);

        // The fact is not a spoken exchange: Mabel has a Fact row but no Interaction rows yet.
        Assert.Equal(0, db.MemoryEvents.Count(m => m.CharacterId == mabelId && m.Kind == MemoryKind.Interaction));
        Assert.Equal(1, db.MemoryEvents.Count(m => m.CharacterId == mabelId && m.Kind == MemoryKind.Fact));
    }
}
