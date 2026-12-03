using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Rating;
using Fenwick.Api.Safety;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.World;

/// <summary>
/// Runs the config-immune minor-safety gate on a piece of text for a session, building the same minor
/// roster (canonical minors, reference-only, and anyone a minor at the session's world date) and recency
/// coreference scene every caller uses. Shared by the turn paths and by gossip (SCRUM-11), so any text that
/// is about to be written into a character's memory is gated identically — there is no second, weaker copy.
/// </summary>
public sealed class SessionInputGate(FenwickDbContext db, MinorSafetyService minorSafety)
{
    /// <summary>How many recent session events feed the coreference scene.</summary>
    public const int SceneWindow = Memory.MemorySummarizer.RecentTurnWindow;

    public async Task<(bool Blocked, string? Reason)> GateAsync(Session session, string text, CancellationToken ct)
    {
        var rating = session.Modes?.ContentRating ?? ContentRating.G;
        var commercial = session.Modes?.CommercialMode ?? false;

        var minorRoster = await LoadMinorRosterAsync(session.WorldDate, ct);
        var minorIds = minorRoster.Select(m => m.CharacterId).ToHashSet();
        var recent = await db.MemoryEvents
            .Where(m => m.SessionId == session.SessionId)
            .OrderByDescending(m => m.TurnIndex)
            .Take(SceneWindow)
            .ToListAsync(ct);
        var scene = BuildScene(recent, await AllCharacterNamesAsync(ct), minorIds);

        var decision = await minorSafety.EvaluateAndLogAsync(
            new MinorSafetyRequest(text, minorRoster, scene),
            new SessionSafetyContext(session.SessionId, rating, commercial),
            ct);

        return (decision.Blocked, decision.Reason);
    }

    public async Task<IReadOnlyList<MinorReferent>> LoadMinorRosterAsync(DateOnly worldDate, CancellationToken ct)
    {
        // A character is a protected minor referent if it originates as a minor, is reference-only, or
        // is a minor at the current world date (a de-aged adult). Derived age is computed in memory, so
        // this stays correct whether the clock has moved or not. The direction is strictly additive:
        // the calendar can enlarge this roster, never shrink it.
        var candidates = await db.Characters
            .Where(c => c.CharacterType != CharacterType.Location)
            .Select(c => new { c.CharacterId, c.Name, c.Birthday, c.OriginatesAsMinor, ReferenceOnly = c.RatingRules != null && c.RatingRules.ReferenceOnly })
            .ToListAsync(ct);

        return candidates
            .Where(c => c.OriginatesAsMinor
                || c.ReferenceOnly
                || WorldCalendar.AgeInYears(c.Birthday, worldDate) is { } age && age < RatingRuleDeriver.AdultAge)
            .Select(m => new MinorReferent(m.CharacterId, m.Name, Array.Empty<string>()))
            .ToList();
    }

    public async Task<IReadOnlyList<(Guid Id, string Name)>> AllCharacterNamesAsync(CancellationToken ct)
    {
        var all = await db.Characters.Select(c => new { c.CharacterId, c.Name }).ToListAsync(ct);
        return all.Select(c => (c.CharacterId, c.Name)).ToList();
    }

    /// <summary>
    /// Deterministic recency scene for coreference: walk recent turns newest-first and collect the
    /// distinct characters named in them, most-recent-first. The LLM-backed resolver (P2) replaces
    /// this heuristic behind <see cref="ICoreferenceResolver"/>.
    /// </summary>
    public static SceneContext BuildScene(
        IReadOnlyList<MemoryEvent> newestFirstEvents,
        IReadOnlyList<(Guid Id, string Name)> allCharacters,
        IReadOnlySet<Guid> minorIds)
    {
        var referents = new List<CharacterReference>();
        var seen = new HashSet<Guid>();

        foreach (var ev in newestFirstEvents)
        {
            foreach (var (id, name) in allCharacters)
            {
                if (seen.Contains(id))
                {
                    continue;
                }

                if (ev.Content.Contains(name, StringComparison.OrdinalIgnoreCase))
                {
                    referents.Add(new CharacterReference(id, name, IsMinor: minorIds.Contains(id)));
                    seen.Add(id);
                }
            }
        }

        return new SceneContext(referents);
    }
}
