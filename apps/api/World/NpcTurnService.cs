using System.Globalization;
using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Rating;
using Fenwick.Api.Safety;
using Fenwick.Api.World.Memory;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.World;

/// <summary>Result of an NPC turn. When <see cref="Blocked"/> is true the model was never called.</summary>
public sealed record NpcTurnResult(bool Blocked, string? BlockReason, string? Reply, string CharacterName);

/// <summary>
/// Drives a single NPC utterance (§4.4): minor-safety gate FIRST, then deterministic prompt
/// assembly, one LLM call, and an append to memory. A blocked input never reaches the model.
/// </summary>
public sealed class NpcTurnService(
    FenwickDbContext db,
    MinorSafetyService minorSafety,
    PromptAssembler promptAssembler,
    WorldStateService worldState,
    MemorySummarizer memorySummarizer,
    Inference.IInferenceClient inference)
{
    private const int RecentTurnWindow = MemorySummarizer.RecentTurnWindow;

    public async Task<NpcTurnResult> TakeTurnAsync(
        Guid sessionId,
        Guid characterId,
        string input,
        CancellationToken cancellationToken = default)
    {
        var session = await db.Sessions
            .Include(s => s.Modes)
            .FirstOrDefaultAsync(s => s.SessionId == sessionId, cancellationToken)
            ?? throw new KeyNotFoundException($"Session {sessionId} not found.");

        var character = await db.Characters
            .Include(c => c.RatingRules)
            .FirstOrDefaultAsync(c => c.CharacterId == characterId, cancellationToken)
            ?? throw new KeyNotFoundException($"Character {characterId} not found.");

        var rating = session.Modes?.ContentRating ?? ContentRating.G;
        var commercial = session.Modes?.CommercialMode ?? false;

        // Deterministic world snapshot (who is actually here, at this location and time). Computed
        // before any model call and reused for the prompt scene below.
        var snapshot = await worldState.GetSnapshotAsync(sessionId, cancellationToken: cancellationToken);

        // Derived age at the session's world date (SCRUM-6): a trusted world input used only to make
        // admission stricter (a de-aged adult cannot be addressed), never to open interaction.
        var derivedAge = WorldCalendar.AgeInYears(character.Birthday, session.WorldDate);

        // Admission (enforcement point 2): locations, characters not permitted at this session's
        // rating, characters who are not present here, and characters who are a minor at the current
        // world date are a hard stop — before the gate, before any model call. Presence makes the
        // addressable set match the "who's here" panel.
        if (character.CharacterType == CharacterType.Location
            || !InteractionPolicy.CanInteract(character.RatingRules, rating)
            || snapshot.Present.All(p => p.CharacterId != characterId)
            || derivedAge is { } addressAge && addressAge < RatingRuleDeriver.AdultAge)
        {
            throw new CharacterUnavailableException(
                $"{character.Name} is not available to interact with in this session.");
        }

        // A character's own dialogue is held to the lower of the session rating and its hard floor.
        var effectiveRating = InteractionPolicy.EffectiveRating(character.RatingRules, rating);

        // Recent turns (newest-first), reused for both coreference scene and prompt context.
        var recentEvents = await db.MemoryEvents
            .Where(m => m.SessionId == sessionId && m.CharacterId == characterId)
            .OrderByDescending(m => m.TurnIndex)
            .Take(RecentTurnWindow)
            .ToListAsync(cancellationToken);

        var minorRoster = await LoadMinorRosterAsync(session.WorldDate, cancellationToken);
        var minorIds = minorRoster.Select(m => m.CharacterId).ToHashSet();
        var scene = BuildScene(recentEvents, await AllCharacterNamesAsync(cancellationToken), minorIds);

        // ---- Minor-safety gate runs FIRST, ahead of any model call ----
        var decision = await minorSafety.EvaluateAndLogAsync(
            new MinorSafetyRequest(input, minorRoster, scene),
            new SessionSafetyContext(sessionId, rating, commercial),
            cancellationToken);

        if (decision.Blocked)
        {
            return new NpcTurnResult(true, decision.Reason, null, character.Name);
        }

        // ---- Deterministic world state (fetched above) feeds the prompt scene ----
        var sceneDescription = DescribeScene(snapshot, character.Name, session.WorldDate, derivedAge);

        // ---- Deterministic prompt assembly + single LLM call ----
        var recentTurns = recentEvents
            .OrderBy(m => m.TurnIndex)
            .Select(m => new ConversationTurn(m.Speaker ?? character.Name, m.Content))
            .ToList();

        // Memory that has aged out of the verbatim window lives in the rolling digest.
        var memoryDigest = await memorySummarizer.GetDigestAsync(sessionId, characterId, cancellationToken);

        var messages = promptAssembler.Assemble(
            new PromptContext(effectiveRating, character, recentTurns, input, sceneDescription, memoryDigest));
        var reply = await inference.CompleteAsync(messages, cancellationToken);

        // ---- Append to memory (append-only) and advance the world clock ----
        var baseIndex = recentEvents.Count == 0 ? 0 : recentEvents.Max(m => m.TurnIndex) + 1;
        var now = DateTimeOffset.UtcNow;

        db.MemoryEvents.Add(NewEvent(sessionId, characterId, baseIndex, Speakers.Player, input, now));
        db.MemoryEvents.Add(NewEvent(sessionId, characterId, baseIndex + 1, character.Name, reply, now));
        session.LastActiveAt = now;
        session.Tick += 1;
        await db.SaveChangesAsync(cancellationToken);

        // Fold any exchanges that have now aged out of the verbatim window into the rolling digest.
        // Synchronous for P1 (a no-op until a full batch has aged out); in production this is a
        // background job so the player's turn never waits on the compression call.
        await memorySummarizer.SummarizeIfDueAsync(sessionId, characterId, cancellationToken);

        return new NpcTurnResult(false, null, reply, character.Name);
    }

    private async Task<IReadOnlyList<MinorReferent>> LoadMinorRosterAsync(DateOnly worldDate, CancellationToken ct)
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

    private async Task<IReadOnlyList<(Guid Id, string Name)>> AllCharacterNamesAsync(CancellationToken ct)
    {
        var all = await db.Characters.Select(c => new { c.CharacterId, c.Name }).ToListAsync(ct);
        return all.Select(c => (c.CharacterId, c.Name)).ToList();
    }

    /// <summary>
    /// Deterministic recency scene for coreference: walk recent turns newest-first and collect the
    /// distinct characters named in them, most-recent-first. The LLM-backed resolver (P2) replaces
    /// this heuristic behind <see cref="ICoreferenceResolver"/>.
    /// </summary>
    private static SceneContext BuildScene(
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

    /// <summary>
    /// Renders the deterministic world snapshot into a scene block, from the speaker's POV. Includes the
    /// session's world date and the speaker's derived age at that date (SCRUM-6), so dialogue reflects a
    /// time-skip. The speaker is always an addressable adult here, so the age is never that of a minor.
    /// </summary>
    private static string DescribeScene(WorldSnapshot snapshot, string speakerName, DateOnly worldDate, int? speakerAge)
    {
        var lines = new List<string>
        {
            $"The date is {worldDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}.",
            $"It is {snapshot.TimeOfDay.ToString().ToLowerInvariant()} at the {snapshot.LocationName}."
        };

        if (speakerAge is { } age)
        {
            lines.Add($"You are {age} years old right now.");
        }

        var others = snapshot.Present
            .Where(p => !string.Equals(p.Name, speakerName, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Name)
            .ToList();

        lines.Add(others.Count > 0
            ? $"Also here right now: {string.Join(", ", others)}."
            : "No one else is here right now.");

        if (!string.IsNullOrWhiteSpace(snapshot.CurrentHappening))
        {
            lines.Add($"Around town: {snapshot.CurrentHappening}");
        }

        return string.Join('\n', lines);
    }

    private static MemoryEvent NewEvent(
        Guid sessionId, Guid characterId, int turnIndex, string speaker, string content, DateTimeOffset at) =>
        new()
        {
            MemoryId = Guid.NewGuid(),
            SessionId = sessionId,
            CharacterId = characterId,
            TurnIndex = turnIndex,
            Kind = MemoryKind.Interaction,
            Speaker = speaker,
            Content = content,
            CreatedAt = at
        };
}
