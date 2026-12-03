using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Rating;
using Fenwick.Api.World.Presence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fenwick.Api.World.Gossip;

/// <summary>One belief copy written by a gossip tick: who passed it to whom, and what the receiver now holds.</summary>
public sealed record GossipSpread(
    Guid RumorId, Guid FromCharacterId, Guid ToCharacterId, string Content, int Hops, bool Drifted);

/// <summary>
/// Graph-based gossip (SCRUM-11): on each world-clock tick, held beliefs (<see cref="MemoryKind.Fact"/>) have a
/// bounded chance to travel one hop along the town's connections — relationship edges, shared affiliations,
/// and co-presence at the current tick. A receiver gets a new <see cref="MemoryKind.Fact"/> with provenance
/// (<see cref="MemoryEvent.HeardFromCharacterId"/>, <see cref="MemoryEvent.Hops"/>), so it surfaces as hearsay,
/// not first-hand knowledge.
/// <para>Invariants:</para>
/// <list type="bullet">
/// <item><b>Deterministic.</b> Every roll is a <see cref="DeterministicRandom"/> function of (session, rumor,
/// teller, receiver, tick) and all iteration is in id order, so the same world state at the same tick always
/// spreads the same way. Re-running a tick is a no-op (receivers already hold the rumor).</item>
/// <item><b>Bounded.</b> One hop per tick from a start-of-tick snapshot (no chaining within a tick), decay per
/// hop, a hop cap, and per-rumor and per-tick write caps — never a broadcast.</item>
/// <item><b>Connected only.</b> A character with no edge to a holder never receives anything.</item>
/// <item><b>Safety.</b> Minors (canonical, reference-only, or de-aged at the world date) neither receive nor
/// pass on beliefs, and every text — original or drifted — passes the config-immune minor-safety gate before
/// it is written. A blocked rumor does not spread; a blocked drift falls back to the already-gated original.</item>
/// <item><b>Never objective.</b> Gossip only ever writes per-character beliefs; it never creates
/// <see cref="WorldFact"/> rows. Hearsay cannot become world truth.</item>
/// </list>
/// </summary>
public sealed class GossipService(
    FenwickDbContext db,
    SessionInputGate gate,
    IScheduleProvider schedules,
    IPresenceEngine presence,
    IHearsayDrifter drifter,
    IOptions<GossipOptions> options,
    IOptions<WorldClockOptions> clockOptions,
    ILogger<GossipService>? logger = null)
{
    private readonly GossipOptions _opt = options.Value;
    private readonly ILogger _log = (ILogger?)logger ?? NullLogger.Instance;

    // Distinct salt so the drift roll for an edge is independent of its spread roll.
    private const int DriftSalt = unchecked((int)0x6D_72_69_66);

    private sealed record Holding(Guid RumorId, string Content, int Hops, DateOnly WorldDate);

    private sealed record Candidate(Guid RumorId, Guid Teller, Guid Receiver, string Content, int Hops, double Roll);

    /// <summary>
    /// Runs one gossip step at the session's current tick and returns the belief copies written (possibly none).
    /// Call it once per world-clock advance.
    /// </summary>
    public async Task<IReadOnlyList<GossipSpread>> RunTickAsync(Guid sessionId, CancellationToken ct = default)
    {
        if (!_opt.Enabled)
        {
            return [];
        }

        var session = await db.Sessions
            .Include(s => s.Modes)
            .FirstOrDefaultAsync(s => s.SessionId == sessionId, ct)
            ?? throw new KeyNotFoundException($"Session {sessionId} not found.");
        var tick = session.Tick;
        var worldDate = session.WorldDate;

        // ---- Who may take part: addressable-kind adults only (mirrors the "Present" filter) ----
        var people = await db.Characters
            .Where(c => c.CharacterType != CharacterType.Location)
            .Select(c => new
            {
                c.CharacterId,
                c.Name,
                c.Birthday,
                c.OriginatesAsMinor,
                ReferenceOnly = c.RatingRules == null || c.RatingRules.ReferenceOnly
            })
            .ToListAsync(ct);
        var eligible = people
            .Where(c => !c.OriginatesAsMinor && !c.ReferenceOnly
                        && !(WorldCalendar.AgeInYears(c.Birthday, worldDate) is { } age && age < RatingRuleDeriver.AdultAge))
            .Select(c => c.CharacterId)
            .ToHashSet();
        if (eligible.Count < 2)
        {
            return [];
        }

        // ---- What everyone holds (start-of-tick snapshot) ----
        var facts = await db.MemoryEvents
            .Where(m => m.SessionId == sessionId && m.Kind == MemoryKind.Fact)
            .Select(m => new { m.MemoryId, m.CharacterId, m.RumorId, m.Content, m.Hops, m.WorldDate })
            .ToListAsync(ct);
        if (facts.Count == 0)
        {
            return [];
        }

        // Everything a character holds, at any date — used to avoid re-delivering a rumor (or identical words).
        var knownRumors = facts.GroupBy(f => f.CharacterId)
            .ToDictionary(g => g.Key, g => g.Select(f => f.RumorId ?? f.MemoryId).ToHashSet());
        var knownContent = facts.GroupBy(f => f.CharacterId)
            .ToDictionary(g => g.Key, g => g.Select(f => Normalize(f.Content)).ToHashSet());

        // What each eligible character can pass on now: beliefs held at/before the world date, under the hop cap,
        // one (closest) copy per rumor.
        var tellable = facts
            .Where(f => eligible.Contains(f.CharacterId) && f.WorldDate <= worldDate && f.Hops < _opt.MaxHops)
            .GroupBy(f => f.CharacterId)
            .ToDictionary(
                g => g.Key,
                g => g.GroupBy(f => f.RumorId ?? f.MemoryId)
                    .Select(r => r.OrderBy(f => f.Hops).ThenBy(f => f.MemoryId).First())
                    .Select(f => new Holding(f.RumorId ?? f.MemoryId, f.Content, f.Hops, f.WorldDate))
                    .OrderBy(h => h.RumorId)
                    .ToList());
        if (tellable.Count == 0)
        {
            return [];
        }

        var edges = await BuildEdgesAsync(session, eligible, ct);

        // ---- Roll every (teller, rumor, receiver) edge ----
        var best = new Dictionary<(Guid Rumor, Guid Receiver), Candidate>();
        foreach (var teller in tellable.Keys.OrderBy(id => id))
        {
            if (!edges.TryGetValue(teller, out var neighbours))
            {
                continue;
            }

            foreach (var holding in tellable[teller])
            {
                var p0 = Math.Pow(_opt.HopDecay, holding.Hops);
                foreach (var (receiver, weight) in neighbours.OrderBy(n => n.Key))
                {
                    if (knownRumors.TryGetValue(receiver, out var rumors) && rumors.Contains(holding.RumorId)
                        || knownContent.TryGetValue(receiver, out var contents) && contents.Contains(Normalize(holding.Content)))
                    {
                        continue;
                    }

                    var roll = DeterministicRandom.Unit(sessionId, holding.RumorId, teller, receiver, tick);
                    if (roll >= weight * p0)
                    {
                        continue;
                    }

                    var candidate = new Candidate(holding.RumorId, teller, receiver, holding.Content, holding.Hops + 1, roll);
                    var key = (holding.RumorId, receiver);
                    if (!best.TryGetValue(key, out var current)
                        || candidate.Hops < current.Hops
                        || candidate.Hops == current.Hops && candidate.Roll < current.Roll)
                    {
                        best[key] = candidate;
                    }
                }
            }
        }

        if (best.Count == 0)
        {
            return [];
        }

        // ---- Bound: per-rumor and per-tick caps, strongest (lowest) rolls first ----
        var chosen = new List<Candidate>();
        var perRumor = new Dictionary<Guid, int>();
        foreach (var c in best.Values.OrderBy(c => c.Roll).ThenBy(c => c.RumorId).ThenBy(c => c.Receiver))
        {
            if (chosen.Count >= _opt.MaxSpreadsPerTick)
            {
                break;
            }

            var n = perRumor.GetValueOrDefault(c.RumorId);
            if (n >= _opt.MaxSpreadsPerRumorPerTick)
            {
                continue;
            }

            perRumor[c.RumorId] = n + 1;
            chosen.Add(c);
        }

        // ---- Gate every distinct text before any write. A blocked rumor does not spread at all. ----
        var gateCache = new Dictionary<string, bool>(StringComparer.Ordinal);
        async Task<bool> PassesAsync(string text)
        {
            if (!gateCache.TryGetValue(text, out var ok))
            {
                var (blocked, _) = await gate.GateAsync(session, text, ct);
                ok = !blocked;
                gateCache[text] = ok;
            }
            return ok;
        }

        var spreads = new List<GossipSpread>();
        var nextIndex = new Dictionary<Guid, int>();
        var driftsUsed = 0;
        var now = DateTimeOffset.UtcNow;

        foreach (var c in chosen)
        {
            if (!await PassesAsync(c.Content))
            {
                continue;
            }

            // Hearsay mutates: sometimes the retelling shifts a detail. The drift is gated too; if it fails the
            // gate (or the drifter produced nothing usable) the already-gated original is passed on instead.
            var content = c.Content;
            var drifted = false;
            if (driftsUsed < _opt.MaxDriftsPerTick
                && DeterministicRandom.Unit(sessionId, c.RumorId, c.Receiver, c.Teller, tick ^ DriftSalt) < _opt.DriftChance)
            {
                driftsUsed++;
                var retold = await drifter.DriftAsync(c.Content, ct);
                if (!string.IsNullOrWhiteSpace(retold)
                    && !string.Equals(Normalize(retold), Normalize(c.Content), StringComparison.Ordinal)
                    && await PassesAsync(retold))
                {
                    content = retold;
                    drifted = true;
                }
            }

            if (!nextIndex.TryGetValue(c.Receiver, out var index))
            {
                index = await NextIndexAsync(sessionId, c.Receiver, ct);
            }
            nextIndex[c.Receiver] = index + 1;

            db.MemoryEvents.Add(new MemoryEvent
            {
                MemoryId = Guid.NewGuid(),
                SessionId = sessionId,
                CharacterId = c.Receiver,
                TurnIndex = index,
                WorldDate = worldDate,
                Kind = MemoryKind.Fact,
                Speaker = null,
                Content = content,
                CreatedAt = now,
                RumorId = c.RumorId,
                HeardFromCharacterId = c.Teller,
                Hops = c.Hops
            });

            spreads.Add(new GossipSpread(c.RumorId, c.Teller, c.Receiver, content, c.Hops, drifted));
        }

        if (spreads.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            _log.LogInformation("Gossip tick {Tick} in session {SessionId}: {Count} belief(s) spread.", tick, sessionId, spreads.Count);
        }

        return spreads;
    }

    /// <summary>
    /// Undirected, weighted connections between eligible characters. Multiple ties between the same pair
    /// combine as independent chances (1 − Π(1 − wᵢ)), so a sister who is also a co-worker is likelier to hear.
    /// </summary>
    private async Task<Dictionary<Guid, Dictionary<Guid, double>>> BuildEdgesAsync(
        Session session, IReadOnlySet<Guid> eligible, CancellationToken ct)
    {
        var miss = new Dictionary<(Guid, Guid), double>();
        void Tie(Guid a, Guid b, double w)
        {
            if (a == b || w <= 0 || !eligible.Contains(a) || !eligible.Contains(b))
            {
                return;
            }

            var key = a.CompareTo(b) < 0 ? (a, b) : (b, a);
            miss[key] = miss.GetValueOrDefault(key, 1.0) * (1.0 - Math.Min(w, 1.0));
        }

        // Relationships. Reciprocal rows (Parent + Child) would double-count the same bond, so each kinship
        // family counts once per pair.
        var relationships = await db.Relationships
            .Select(r => new { r.FromCharacterId, r.ToCharacterId, r.Kind })
            .ToListAsync(ct);
        foreach (var g in relationships
                     .Select(r => new
                     {
                         Pair = r.FromCharacterId.CompareTo(r.ToCharacterId) < 0
                             ? (r.FromCharacterId, r.ToCharacterId)
                             : (r.ToCharacterId, r.FromCharacterId),
                         Weight = RelationshipWeight(r.Kind),
                         Family = TieFamily(r.Kind)
                     })
                     .GroupBy(r => (r.Pair, r.Family)))
        {
            Tie(g.Key.Pair.Item1, g.Key.Pair.Item2, g.Max(r => r.Weight));
        }

        // Shared affiliation (same place, any kind).
        var affiliations = await db.Affiliations
            .Select(a => new { a.CharacterId, a.LocationId })
            .ToListAsync(ct);
        foreach (var place in affiliations.GroupBy(a => a.LocationId))
        {
            var members = place.Select(a => a.CharacterId).Distinct().OrderBy(id => id).ToList();
            for (var i = 0; i < members.Count; i++)
            for (var j = i + 1; j < members.Count; j++)
            {
                Tie(members[i], members[j], _opt.SharedAffiliationWeight);
            }
        }

        // Co-presence right now: the same deterministic presence query the scene uses, run per location.
        var entries = await schedules.GetSchedulesAsync(ct);
        var timeOfDay = TimeOfDayClock.FromTick(session.Tick, clockOptions.Value.TicksPerPeriod);
        var role = DemoWorld.ResolveRole(session.PlayerRole);
        foreach (var location in entries.Select(e => e.LocationId).Distinct().OrderBy(id => id))
        {
            var here = RoleInversion.ApplyToPresence(
                    presence.WhoIsAt(new PresenceQuery(session.SessionId, location, timeOfDay, session.Tick, entries)),
                    role)
                .Distinct().OrderBy(id => id).ToList();
            for (var i = 0; i < here.Count; i++)
            for (var j = i + 1; j < here.Count; j++)
            {
                Tie(here[i], here[j], _opt.CoPresenceWeight);
            }
        }

        var edges = new Dictionary<Guid, Dictionary<Guid, double>>();
        foreach (var ((a, b), m) in miss)
        {
            var w = 1.0 - m;
            (edges.TryGetValue(a, out var na) ? na : edges[a] = new())[b] = w;
            (edges.TryGetValue(b, out var nb) ? nb : edges[b] = new())[a] = w;
        }

        return edges;
    }

    private double RelationshipWeight(RelationshipKind kind) => kind switch
    {
        RelationshipKind.Spouse or RelationshipKind.Parent or RelationshipKind.Child or RelationshipKind.Sibling
            or RelationshipKind.Grandparent or RelationshipKind.Grandchild => _opt.FamilyWeight,
        RelationshipKind.Friend => _opt.FriendWeight,
        RelationshipKind.Colleague or RelationshipKind.Mentor => _opt.WorkTieWeight,
        RelationshipKind.Rival => _opt.RivalWeight,
        _ => 0.0
    };

    // Reciprocal kinds collapse to one family so a Parent row and its Child row are one bond, not two.
    private static string TieFamily(RelationshipKind kind) => kind switch
    {
        RelationshipKind.Spouse or RelationshipKind.Parent or RelationshipKind.Child or RelationshipKind.Sibling
            or RelationshipKind.Grandparent or RelationshipKind.Grandchild => "family",
        RelationshipKind.Colleague or RelationshipKind.Mentor => "work",
        _ => kind.ToString()
    };

    private async Task<int> NextIndexAsync(Guid sessionId, Guid characterId, CancellationToken ct)
    {
        var max = await db.MemoryEvents
            .Where(m => m.SessionId == sessionId && m.CharacterId == characterId)
            .Select(m => (int?)m.TurnIndex)
            .MaxAsync(ct);
        return (max ?? -1) + 1;
    }

    private static string Normalize(string text) => text.Trim().ToLowerInvariant();
}
