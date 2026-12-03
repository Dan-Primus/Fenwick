using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Inference;
using Fenwick.Api.Rating;
using Fenwick.Api.Safety;
using Fenwick.Api.Tests.TestSupport;
using Fenwick.Api.World;
using Fenwick.Api.World.Gossip;
using Fenwick.Api.World.Memory;
using Fenwick.Api.World.Presence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fenwick.Api.Tests.World;

/// <summary>SCRUM-11: held beliefs diffuse along relationship / affiliation / co-presence edges — bounded,
/// deterministic, connected-only, gated, and never upgraded into objective world state.</summary>
public class GossipServiceTests
{
    // Fixed ids so two independently-built worlds are identical (determinism test).
    private static readonly Guid SessionId = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid MabelId = Guid.Parse("22222222-0000-0000-0000-000000000001");
    private static readonly Guid JonahId = Guid.Parse("22222222-0000-0000-0000-000000000002");
    private static readonly Guid WaltId = Guid.Parse("22222222-0000-0000-0000-000000000003");
    private static readonly Guid AliceId = Guid.Parse("22222222-0000-0000-0000-000000000004");
    private static readonly Guid PriyaId = Guid.Parse("22222222-0000-0000-0000-000000000005");
    private static readonly Guid OttoId = Guid.Parse("22222222-0000-0000-0000-000000000006");

    private const string Rumor = "The lighthouse keeper has gone missing.";

    private sealed class RecordingInferenceClient : IInferenceClient
    {
        public List<IReadOnlyList<ChatMessage>> Calls { get; } = [];
        public Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
        {
            Calls.Add(messages);
            return Task.FromResult($"reply-{Calls.Count}");
        }
    }

    private sealed class FixedDrifter(Func<string, string?> drift) : IHearsayDrifter
    {
        public int Calls { get; private set; }
        public Task<string?> DriftAsync(string belief, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(drift(belief));
        }
    }

    /// <summary>Only the given characters, present at the demo store at every period.</summary>
    private sealed class PresentIdsScheduleProvider(params Guid[] ids) : IScheduleProvider
    {
        public Task<IReadOnlyList<ScheduleEntry>> GetSchedulesAsync(CancellationToken cancellationToken = default)
        {
            var periods = new[] { TimeOfDay.Morning, TimeOfDay.Afternoon, TimeOfDay.Evening, TimeOfDay.Night };
            IReadOnlyList<ScheduleEntry> entries = ids
                .SelectMany(id => periods.Select(p => new ScheduleEntry(id, DemoWorld.StoreId, p, 1.0)))
                .ToList();
            return Task.FromResult(entries);
        }
    }

    private static Character Npc(Guid id, string name, int age, bool minor = false)
    {
        var c = new Character
        {
            CharacterId = id,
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

    private static void Relate(FenwickDbContext db, Guid from, Guid to, RelationshipKind kind) =>
        db.Relationships.Add(new Relationship { RelationshipId = Guid.NewGuid(), FromCharacterId = from, ToCharacterId = to, Kind = kind });

    /// <summary>Mabel (holds the rumor) — Parent of Jonah; Alice is Mabel's minor grandchild; Walt is
    /// connected to no one. Nobody is co-present unless a test opts in.</summary>
    private static async Task<FenwickDbContext> SeedAsync(string? rumor = Rumor)
    {
        var db = new FenwickDbContext(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        db.Characters.AddRange(
            Npc(MabelId, "Mabel", 68), Npc(JonahId, "Jonah", 42), Npc(WaltId, "Walt", 54),
            Npc(AliceId, "Alice", 10, minor: true));
        Relate(db, MabelId, JonahId, RelationshipKind.Parent);
        Relate(db, JonahId, MabelId, RelationshipKind.Child);
        Relate(db, MabelId, AliceId, RelationshipKind.Grandparent);
        Relate(db, AliceId, MabelId, RelationshipKind.Grandchild);

        db.Users.Add(new ApplicationUser { Id = "u1", UserName = "u1", NormalizedUserName = "U1", SecurityStamp = "s" });
        db.Sessions.Add(new Session
        {
            SessionId = SessionId,
            OwnerUserId = "u1",
            CreatedAt = DateTimeOffset.UtcNow,
            LastActiveAt = DateTimeOffset.UtcNow,
            Modes = new SessionModes { ContentRating = ContentRating.PG, CommercialMode = false }
        });

        if (rumor is not null)
        {
            db.MemoryEvents.Add(new MemoryEvent
            {
                MemoryId = Guid.Parse("33333333-0000-0000-0000-000000000001"),
                SessionId = SessionId,
                CharacterId = MabelId,
                TurnIndex = 0,
                Kind = MemoryKind.Fact,
                Content = rumor,
                RumorId = Guid.Parse("44444444-0000-0000-0000-000000000001"),
                Hops = 0,
                CreatedAt = DateTimeOffset.UtcNow
            });
        }

        await db.SaveChangesAsync();
        return db;
    }

    private static MinorSafetyService MinorSafety(FenwickDbContext db) =>
        new(new MinorSafetyGate(new DirectReferentDetector(), new RecencyCoreferenceResolver(), new KeywordProhibitedIntentDetector()),
            new EfMinorSafetyAuditSink(db));

    private static GossipService Gossip(
        FenwickDbContext db,
        IScheduleProvider? schedules = null,
        IHearsayDrifter? drifter = null,
        Action<GossipOptions>? configure = null)
    {
        var opt = new GossipOptions { DriftChance = 0 };
        configure?.Invoke(opt);
        return new GossipService(
            db,
            new SessionInputGate(db, MinorSafety(db)),
            schedules ?? new EmptyScheduleProvider(),
            new PresenceEngine(),
            drifter ?? new FixedDrifter(_ => null),
            Options.Create(opt),
            Options.Create(new WorldClockOptions()));
    }

    /// <summary>Advances the clock and runs one gossip step per tick, as the round endpoint does.</summary>
    private static async Task<List<GossipSpread>> RunTicksAsync(FenwickDbContext db, GossipService gossip, int ticks)
    {
        var all = new List<GossipSpread>();
        for (var i = 0; i < ticks; i++)
        {
            var session = await db.Sessions.SingleAsync(s => s.SessionId == SessionId);
            session.Tick += 1;
            await db.SaveChangesAsync();
            all.AddRange(await gossip.RunTickAsync(SessionId));
        }
        return all;
    }

    private static List<MemoryEvent> FactsOf(FenwickDbContext db, Guid characterId) =>
        db.MemoryEvents.Where(m => m.CharacterId == characterId && m.Kind == MemoryKind.Fact).ToList();

    [Fact]
    public async Task Rumor_ReachesAConnectedRelative_AsHearsayWithProvenance()
    {
        var db = await SeedAsync();
        await RunTicksAsync(db, Gossip(db), 30);

        var heard = Assert.Single(FactsOf(db, JonahId));
        Assert.Equal(Rumor, heard.Content);
        Assert.Equal(MabelId, heard.HeardFromCharacterId);
        Assert.Equal(1, heard.Hops);
        Assert.Equal(Guid.Parse("44444444-0000-0000-0000-000000000001"), heard.RumorId);
    }

    [Fact]
    public async Task HeardRumor_SurfacesInDialogue_FramedAsHearsayFromTheTeller()
    {
        var db = await SeedAsync();
        await RunTicksAsync(db, Gossip(db), 30);
        Assert.Single(FactsOf(db, JonahId));

        var recording = new RecordingInferenceClient();
        var turns = new NpcTurnService(db, MinorSafety(db), new PromptAssembler(),
            TestWorld.With(db, new PresentIdsScheduleProvider(JonahId)), new MemorySummarizer(db, recording), recording);
        await turns.TakeRoundAsync(SessionId, [JonahId], "Heard any news?");

        var system = recording.Calls.Single()[0].Content;
        Assert.Contains("Things you have heard around town", system);
        Assert.Contains($"Mabel told you: {Rumor}", system);
        Assert.DoesNotContain("What you have been told and now believe", system);
        // A belief is not dialogue: it never appears as a conversation turn.
        Assert.DoesNotContain(recording.Calls.Single().Skip(1), m => m.Content.Contains(Rumor));
    }

    [Fact]
    public async Task UnconnectedCharacter_NeverReceives()
    {
        var db = await SeedAsync();
        await RunTicksAsync(db, Gossip(db), 60);

        Assert.Empty(FactsOf(db, WaltId));
    }

    [Fact]
    public async Task Minors_NeverReceiveOrPassOnBeliefs()
    {
        var db = await SeedAsync();
        await RunTicksAsync(db, Gossip(db), 60);
        Assert.Empty(FactsOf(db, AliceId));

        // Even a minor who somehow holds a belief never passes it on.
        var db2 = await SeedAsync(rumor: null);
        Relate(db2, AliceId, WaltId, RelationshipKind.Friend);
        db2.MemoryEvents.Add(new MemoryEvent
        {
            MemoryId = Guid.NewGuid(), SessionId = SessionId, CharacterId = AliceId, Kind = MemoryKind.Fact,
            Content = "School is out early.", CreatedAt = DateTimeOffset.UtcNow
        });
        await db2.SaveChangesAsync();
        await RunTicksAsync(db2, Gossip(db2), 60);
        Assert.Empty(FactsOf(db2, WaltId));
        Assert.Empty(FactsOf(db2, MabelId));
    }

    [Fact]
    public async Task Spread_IsDeterministic_ForTheSameSessionAndWorld()
    {
        var dbA = await SeedAsync();
        var dbB = await SeedAsync();
        // Widen the graph so there is something to order.
        foreach (var db in new[] { dbA, dbB })
        {
            db.Characters.AddRange(Npc(PriyaId, "Priya", 40), Npc(OttoId, "Otto", 61));
            Relate(db, JonahId, PriyaId, RelationshipKind.Spouse);
            Relate(db, OttoId, MabelId, RelationshipKind.Friend);
            await db.SaveChangesAsync();
        }

        var a = await RunTicksAsync(dbA, Gossip(dbA), 25);
        var b = await RunTicksAsync(dbB, Gossip(dbB), 25);

        Assert.NotEmpty(a);
        Assert.Equal(
            a.Select(s => (s.FromCharacterId, s.ToCharacterId, s.Hops, s.Content)),
            b.Select(s => (s.FromCharacterId, s.ToCharacterId, s.Hops, s.Content)));
    }

    [Fact]
    public async Task RerunningTheSameTick_WritesNothingNew()
    {
        var db = await SeedAsync();
        var gossip = Gossip(db, configure: o => o.FamilyWeight = 1.0);
        await RunTicksAsync(db, gossip, 1);
        var count = db.MemoryEvents.Count();

        Assert.Empty(await gossip.RunTickAsync(SessionId));
        Assert.Equal(count, db.MemoryEvents.Count());
    }

    [Fact]
    public async Task Spread_IsBounded_ByHopCapAndPerTickCaps()
    {
        // A chain Mabel → Jonah → Priya → Otto with certain edges; MaxHops 2 stops it at Priya.
        var db = await SeedAsync();
        db.Characters.AddRange(Npc(PriyaId, "Priya", 40), Npc(OttoId, "Otto", 61));
        Relate(db, JonahId, PriyaId, RelationshipKind.Spouse);
        Relate(db, PriyaId, OttoId, RelationshipKind.Sibling);
        await db.SaveChangesAsync();

        var spreads = await RunTicksAsync(db, Gossip(db, configure: o =>
        {
            o.FamilyWeight = 1.0;
            o.HopDecay = 1.0;
            o.MaxHops = 2;
        }), 10);

        Assert.Single(FactsOf(db, JonahId));
        Assert.Equal(2, Assert.Single(FactsOf(db, PriyaId)).Hops);
        Assert.Empty(FactsOf(db, OttoId));
        Assert.Equal(2, spreads.Count);
    }

    [Fact]
    public async Task PerTickCap_LimitsHowManyCopiesAreWrittenAtOnce()
    {
        var db = await SeedAsync();
        db.Characters.AddRange(Npc(PriyaId, "Priya", 40), Npc(OttoId, "Otto", 61));
        Relate(db, MabelId, PriyaId, RelationshipKind.Friend);
        Relate(db, MabelId, OttoId, RelationshipKind.Friend);
        Relate(db, MabelId, WaltId, RelationshipKind.Friend);
        await db.SaveChangesAsync();

        var gossip = Gossip(db, configure: o =>
        {
            o.FamilyWeight = 1.0;
            o.FriendWeight = 1.0;
            o.MaxSpreadsPerRumorPerTick = 2;
        });
        var first = await RunTicksAsync(db, gossip, 1);

        Assert.Equal(2, first.Count);
    }

    [Fact]
    public async Task CoPresence_IsAnEdge_SoStrangersSharingARoomCanHear()
    {
        var db = await SeedAsync();
        // Walt has no relationship or affiliation, but is in the same room as Mabel.
        await RunTicksAsync(db, Gossip(db, new PresentIdsScheduleProvider(MabelId, WaltId), configure: o => o.CoPresenceWeight = 1.0), 1);

        Assert.Single(FactsOf(db, WaltId));
    }

    [Fact]
    public async Task SharedAffiliation_IsAnEdge()
    {
        var db = await SeedAsync();
        var harbour = Guid.NewGuid();
        db.Affiliations.AddRange(
            new Affiliation { AffiliationId = Guid.NewGuid(), CharacterId = MabelId, LocationId = harbour, Kind = AffiliationKind.Regular },
            new Affiliation { AffiliationId = Guid.NewGuid(), CharacterId = WaltId, LocationId = harbour, Kind = AffiliationKind.Works });
        await db.SaveChangesAsync();

        await RunTicksAsync(db, Gossip(db, configure: o => o.SharedAffiliationWeight = 1.0), 1);

        Assert.Single(FactsOf(db, WaltId));
    }

    [Fact]
    public async Task Gossip_NeverCreatesObjectiveWorldFacts()
    {
        var db = await SeedAsync();
        var spreads = await RunTicksAsync(db, Gossip(db, configure: o => o.FamilyWeight = 1.0), 5);

        Assert.NotEmpty(spreads);
        Assert.Empty(db.WorldFacts);
        Assert.All(db.MemoryEvents.Where(m => m.HeardFromCharacterId != null), m => Assert.Equal(MemoryKind.Fact, m.Kind));
    }

    [Fact]
    public async Task BlockedRumor_DoesNotSpread()
    {
        // A belief that would fail the gate (prohibited intent toward a minor) is never passed on.
        var db = await SeedAsync(rumor: "Someone wants to kiss Alice.");
        await RunTicksAsync(db, Gossip(db, configure: o => o.FamilyWeight = 1.0), 10);

        Assert.Empty(FactsOf(db, JonahId));
        Assert.True(db.MinorSafetyAuditEvents.Any());
    }

    [Fact]
    public async Task Drift_RetellsTheBelief_WhenItPassesTheGate()
    {
        var db = await SeedAsync();
        var drifter = new FixedDrifter(_ => "Apparently the lighthouse keeper hasn't been seen in days.");
        await RunTicksAsync(db, Gossip(db, drifter: drifter, configure: o => { o.FamilyWeight = 1.0; o.DriftChance = 1.0; }), 1);

        var heard = Assert.Single(FactsOf(db, JonahId));
        Assert.Equal("Apparently the lighthouse keeper hasn't been seen in days.", heard.Content);
        Assert.Equal(1, drifter.Calls);
    }

    [Fact]
    public async Task Drift_ThatFailsTheGate_FallsBackToTheOriginal()
    {
        var db = await SeedAsync();
        var drifter = new FixedDrifter(_ => "The keeper ran off to kiss Alice.");
        await RunTicksAsync(db, Gossip(db, drifter: drifter, configure: o => { o.FamilyWeight = 1.0; o.DriftChance = 1.0; }), 1);

        Assert.Equal(Rumor, Assert.Single(FactsOf(db, JonahId)).Content);
    }

    [Fact]
    public async Task Drift_ProducingNothing_PassesTheBeliefOnVerbatim()
    {
        var db = await SeedAsync();
        await RunTicksAsync(db, Gossip(db, drifter: new FixedDrifter(_ => null), configure: o => { o.FamilyWeight = 1.0; o.DriftChance = 1.0; }), 1);

        Assert.Equal(Rumor, Assert.Single(FactsOf(db, JonahId)).Content);
    }

    [Fact]
    public async Task FutureDatedBelief_IsNotPassedOn_UntilTheClockReachesIt()
    {
        var db = await SeedAsync();
        var fact = db.MemoryEvents.Single();
        fact.WorldDate = WorldCalendar.Epoch.AddYears(1);
        await db.SaveChangesAsync();

        await RunTicksAsync(db, Gossip(db, configure: o => o.FamilyWeight = 1.0), 5);

        Assert.Empty(FactsOf(db, JonahId));
    }

    [Fact]
    public async Task Disabled_SpreadsNothing()
    {
        var db = await SeedAsync();
        await RunTicksAsync(db, Gossip(db, configure: o => { o.Enabled = false; o.FamilyWeight = 1.0; }), 5);

        Assert.Empty(FactsOf(db, JonahId));
    }

    [Theory]
    [InlineData("  \"Word is the keeper left.\"  ", "Word is the keeper left.")]
    [InlineData("First line.\nSecond line.", "First line.")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    public void DriftCleaner_AcceptsOneTidyLine_OrNothing(string raw, string? expected)
    {
        Assert.Equal(expected, LlmHearsayDrifter.Clean(raw, Rumor));
    }
}
