using System.Globalization;
using System.Text;
using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Rating;
using Fenwick.Api.Safety;
using Fenwick.Api.World.Memory;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.World;

/// <summary>Result of an NPC turn. When <see cref="Blocked"/> is true the model was never called.</summary>
public sealed record NpcTurnResult(bool Blocked, string? BlockReason, string? Reply, string CharacterName);

/// <summary>One character's contribution to a multi-character round.</summary>
public sealed record NpcReply(Guid CharacterId, string CharacterName, string Reply);

/// <summary>
/// Result of a multi-character round. A blocked input is blocked for the whole round — no character
/// replies and the clock does not advance. Otherwise <see cref="Replies"/> is in speaking order.
/// </summary>
public sealed record NpcRoundResult(
    bool Blocked, string? BlockReason, IReadOnlyList<NpcReply> Replies, ClockChange? Clock = null);

/// <summary>
/// How a turn moved the world clock (SCRUM-13), for surfacing to the player. <see cref="Cue"/> is the phrase
/// that caused a jump; <see cref="Note"/> explains a jump that was refused at a safety boundary.
/// </summary>
public sealed record ClockChange(
    ClockAdvanceKind Kind, Presence.TimeOfDay TimeOfDay, DateOnly WorldDate, string? Cue, string? Note = null);

/// <summary>
/// Result of a <see cref="TurnIntent.Direct"/> draft: the player-character's suggested line. Nothing is
/// written — the player accepts or edits <see cref="Draft"/> and then sends it as <see cref="TurnIntent.Say"/>
/// to commit. A blocked stage direction never reached the model and carries no draft.
/// </summary>
public sealed record PlayerDraftResult(bool Blocked, string? BlockReason, string? Draft);

/// <summary>
/// Result of an <see cref="TurnIntent.Establish"/> beat. When not blocked, <see cref="Recipients"/> names
/// the characters who learned the belief (empty if no one addressable was present to receive it).
/// </summary>
public sealed record EstablishResult(
    bool Blocked, string? BlockReason, bool Acknowledged, IReadOnlyList<string> Recipients);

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

    private readonly SessionInputGate _gate = new(db, minorSafety);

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
        // Memory is a filtered view over the world date (SCRUM-6): the character recalls only what
        // happened at or before the current world date. The safety coref scene above stays unfiltered
        // (it may only ever be stricter). The TurnIndex still comes from the full history, so indices
        // stay monotonic across time-skips.
        var recentTurns = recentEvents
            .Where(m => m.Kind == MemoryKind.Interaction && m.WorldDate <= session.WorldDate)
            .OrderBy(m => m.TurnIndex)
            .Select(m => new ConversationTurn(m.Speaker ?? character.Name, m.Content))
            .ToList();

        // Memory that has aged out of the verbatim window lives in the rolling digest.
        var memoryDigest = await memorySummarizer.GetDigestAsync(sessionId, characterId, cancellationToken);
        var (beliefs, hearsay) = await LoadBeliefsAsync(sessionId, characterId, session.WorldDate, cancellationToken);

        var messages = promptAssembler.Assemble(
            new PromptContext(effectiveRating, character, recentTurns, input, sceneDescription, memoryDigest, beliefs, hearsay));
        var reply = await inference.CompleteAsync(messages, cancellationToken);

        // ---- Append to memory (append-only) and advance the world clock ----
        var baseIndex = recentEvents.Count == 0 ? 0 : recentEvents.Max(m => m.TurnIndex) + 1;
        var now = DateTimeOffset.UtcNow;

        db.MemoryEvents.Add(NewEvent(sessionId, characterId, baseIndex, Speakers.Player, input, session.WorldDate, now));
        db.MemoryEvents.Add(NewEvent(sessionId, characterId, baseIndex + 1, character.Name, reply, session.WorldDate, now));
        session.LastActiveAt = now;
        await AdvanceClockAsync(session, input, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        // Fold any exchanges that have now aged out of the verbatim window into the rolling digest.
        // Synchronous for P1 (a no-op until a full batch has aged out); in production this is a
        // background job so the player's turn never waits on the compression call.
        await memorySummarizer.SummarizeIfDueAsync(sessionId, characterId, cancellationToken);

        return new NpcTurnResult(false, null, reply, character.Name);
    }

    /// <summary>The most characters a single round will drive, as a guard against an outsized request.</summary>
    private const int MaxRoundTargets = 8;

    /// <summary>
    /// Drives a multi-character round: several present characters answer the same input, <em>in order</em>,
    /// each one seeing the replies already given in this round, and the world clock advances <strong>once</strong>
    /// (not once per character). The minor-safety gate runs on the input a single time; if it blocks, the
    /// whole round is refused and no character replies. Admission is enforced per character against one
    /// shared snapshot, so a selected character who is a location, not present, de-aged, or not permitted at
    /// this rating is simply dropped — it never speaks.
    /// </summary>
    public async Task<NpcRoundResult> TakeRoundAsync(
        Guid sessionId,
        IReadOnlyList<Guid> characterIds,
        string input,
        CancellationToken cancellationToken = default)
    {
        var session = await db.Sessions
            .Include(s => s.Modes)
            .FirstOrDefaultAsync(s => s.SessionId == sessionId, cancellationToken)
            ?? throw new KeyNotFoundException($"Session {sessionId} not found.");

        var rating = session.Modes?.ContentRating ?? ContentRating.G;
        var commercial = session.Modes?.CommercialMode ?? false;

        // One deterministic snapshot for the whole round, so presence/time do not shift mid-round.
        var snapshot = await worldState.GetSnapshotAsync(sessionId, cancellationToken: cancellationToken);

        // Distinct requested ids, order preserved, capped.
        var orderedIds = new List<Guid>();
        var seenIds = new HashSet<Guid>();
        foreach (var id in characterIds)
        {
            if (seenIds.Add(id))
            {
                orderedIds.Add(id);
            }

            if (orderedIds.Count >= MaxRoundTargets)
            {
                break;
            }
        }

        var characters = (await db.Characters.Include(c => c.RatingRules)
                .Where(c => orderedIds.Contains(c.CharacterId))
                .ToListAsync(cancellationToken))
            .ToDictionary(c => c.CharacterId);

        // Admission (enforcement point 2) per character against the shared snapshot. A character that is
        // not addressable is dropped from the round rather than failing it.
        var targets = new List<Character>();
        foreach (var id in orderedIds)
        {
            if (!characters.TryGetValue(id, out var c))
            {
                continue;
            }

            var age = WorldCalendar.AgeInYears(c.Birthday, session.WorldDate);
            var admissible = c.CharacterType != CharacterType.Location
                && InteractionPolicy.CanInteract(c.RatingRules, rating)
                && snapshot.Present.Any(p => p.CharacterId == id)
                && !(age is { } a && a < RatingRuleDeriver.AdultAge);
            if (admissible)
            {
                targets.Add(c);
            }
        }

        if (targets.Count == 0)
        {
            throw new CharacterUnavailableException(
                "None of the selected characters are available to interact with in this session.");
        }

        // ---- Minor-safety gate runs ONCE on the input, ahead of any model call ----
        var minorRoster = await LoadMinorRosterAsync(session.WorldDate, cancellationToken);
        var minorIds = minorRoster.Select(m => m.CharacterId).ToHashSet();
        var recentAcrossSession = await db.MemoryEvents
            .Where(m => m.SessionId == sessionId)
            .OrderByDescending(m => m.TurnIndex)
            .Take(RecentTurnWindow)
            .ToListAsync(cancellationToken);
        var corefScene = BuildScene(recentAcrossSession, await AllCharacterNamesAsync(cancellationToken), minorIds);

        var decision = await minorSafety.EvaluateAndLogAsync(
            new MinorSafetyRequest(input, minorRoster, corefScene),
            new SessionSafetyContext(sessionId, rating, commercial),
            cancellationToken);

        if (decision.Blocked)
        {
            return new NpcRoundResult(true, decision.Reason, Array.Empty<NpcReply>());
        }

        // ---- Each target replies in turn, seeing the earlier replies in this round ----
        var now = DateTimeOffset.UtcNow;
        var priorReplies = new List<(string Name, string Text)>();
        var replies = new List<NpcReply>();

        foreach (var character in targets)
        {
            var derivedAge = WorldCalendar.AgeInYears(character.Birthday, session.WorldDate);
            var effectiveRating = InteractionPolicy.EffectiveRating(character.RatingRules, rating);

            var recentEvents = await db.MemoryEvents
                .Where(m => m.SessionId == sessionId && m.CharacterId == character.CharacterId)
                .OrderByDescending(m => m.TurnIndex)
                .Take(RecentTurnWindow)
                .ToListAsync(cancellationToken);

            var sceneDescription = DescribeScene(snapshot, character.Name, session.WorldDate, derivedAge, priorReplies);

            // Filtered view over the world date (SCRUM-6): recall only what happened at or before now.
            var recentTurns = recentEvents
                .Where(m => m.Kind == MemoryKind.Interaction && m.WorldDate <= session.WorldDate)
                .OrderBy(m => m.TurnIndex)
                .Select(m => new ConversationTurn(m.Speaker ?? character.Name, m.Content))
                .ToList();

            var memoryDigest = await memorySummarizer.GetDigestAsync(sessionId, character.CharacterId, cancellationToken);
            var (beliefs, hearsay) = await LoadBeliefsAsync(sessionId, character.CharacterId, session.WorldDate, cancellationToken);

            var messages = promptAssembler.Assemble(
                new PromptContext(effectiveRating, character, recentTurns, input, sceneDescription, memoryDigest, beliefs, hearsay));
            var reply = await inference.CompleteAsync(messages, cancellationToken);

            var baseIndex = recentEvents.Count == 0 ? 0 : recentEvents.Max(m => m.TurnIndex) + 1;
            db.MemoryEvents.Add(NewEvent(sessionId, character.CharacterId, baseIndex, Speakers.Player, input, session.WorldDate, now));
            db.MemoryEvents.Add(NewEvent(sessionId, character.CharacterId, baseIndex + 1, character.Name, reply, session.WorldDate, now));

            priorReplies.Add((character.Name, reply));
            replies.Add(new NpcReply(character.CharacterId, character.Name, reply));
        }

        // ---- Advance the world clock ONCE for the whole round, by what the player said (SCRUM-13) ----
        session.LastActiveAt = now;
        var clock = await AdvanceClockAsync(session, input, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        foreach (var reply in replies)
        {
            await memorySummarizer.SummarizeIfDueAsync(sessionId, reply.CharacterId, cancellationToken);
        }

        return new NpcRoundResult(false, null, replies, clock);
    }

    /// <summary>
    /// Moves the session clock for a committed turn (SCRUM-13). With content-aware advance on, the player's
    /// words decide: idle chatter holds, an ordinary line ticks once, a time cue jumps to that time-of-day and,
    /// across midnight, rolls the world date. A date roll is refused if it would carry anyone across the
    /// under-18 / 18+ line (SCRUM-6: that is a deliberate calendar gesture, never a side effect) — the turn
    /// then ticks once instead. Called before the save; does not save.
    /// </summary>
    private async Task<ClockChange> AdvanceClockAsync(Session session, string input, CancellationToken ct)
    {
        var options = worldState.Clock;
        var decision = options.ContentAware
            ? WorldClockPolicy.Decide(input, session.Tick, options.TicksPerPeriod)
            : new ClockDecision(ClockAdvanceKind.Tick, session.Tick + 1, 0, null);

        string? note = null;
        if (decision is { Kind: ClockAdvanceKind.Jump, DaysAdvanced: > 0 })
        {
            var newDate = session.WorldDate.AddDays(decision.DaysAdvanced);
            var birthdays = await db.Characters
                .Where(c => c.CharacterType != CharacterType.Location && c.Birthday != null)
                .Select(c => c.Birthday)
                .ToListAsync(ct);

            if (WorldClockPolicy.CrossesAdulthood(birthdays, session.WorldDate, newDate))
            {
                note = "Skipping ahead would carry someone across their 18th birthday — use the calendar for that.";
                decision = new ClockDecision(ClockAdvanceKind.Tick, session.Tick + 1, 0, decision.Cue);
            }
            else
            {
                session.WorldDate = newDate;
            }
        }

        session.Tick = decision.NewTick;
        return new ClockChange(
            decision.Kind,
            Presence.TimeOfDayClock.FromTick(session.Tick, options.TicksPerPeriod),
            session.WorldDate,
            decision.Cue,
            note);
    }

    /// <summary>
    /// <see cref="TurnIntent.Direct"/>: the player gives a stage direction ("have me gently decline") and the
    /// model drafts the <em>player-character's</em> line in the first person. The minor-safety gate runs on the
    /// direction FIRST — a blocked direction never reaches the model. Nothing is written: no memory event, no
    /// tick. The player accepts or edits the draft and then sends it as <see cref="TurnIntent.Say"/> to commit.
    /// </summary>
    public async Task<PlayerDraftResult> DraftPlayerLineAsync(
        Guid sessionId,
        string direction,
        CancellationToken cancellationToken = default)
    {
        var session = await db.Sessions
            .Include(s => s.Modes)
            .FirstOrDefaultAsync(s => s.SessionId == sessionId, cancellationToken)
            ?? throw new KeyNotFoundException($"Session {sessionId} not found.");

        // Gate FIRST — before any model call or write, exactly as Say does (no new bypass).
        var (blocked, reason) = await GateAsync(session, direction, cancellationToken);
        if (blocked)
        {
            return new PlayerDraftResult(true, reason, null);
        }

        var snapshot = await worldState.GetSnapshotAsync(sessionId, cancellationToken: cancellationToken);
        var messages = BuildDraftPrompt(session, snapshot, direction);
        var draft = await inference.CompleteAsync(messages, cancellationToken);

        return new PlayerDraftResult(false, null, CleanDraft(draft));
    }

    /// <summary>Tidies a drafted line for dropping into the player's input box: trims whitespace and a
    /// single pair of wrapping quotes the model sometimes adds despite being asked not to.</summary>
    private static string CleanDraft(string raw)
    {
        var text = raw.Trim();
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
        {
            text = text[1..^1].Trim();
        }
        return text;
    }

    /// <summary>
    /// <see cref="TurnIntent.Establish"/> (SCRUM-9): a world/story beat is recorded as a held belief
    /// (<see cref="MemoryKind.Fact"/>) for a chosen <see cref="KnowledgeScope"/> — only the addressed
    /// character(s), or every character present in the deterministic scene. Memory is partitioned per
    /// character, so the belief is never omniscient; absent characters never receive it. With
    /// <see cref="KnowledgeScope.Objective"/> (SCRUM-10) the beat is instead stored as objective world state
    /// at the current location — self-evident, perceived by presence, with no per-character copy. The
    /// minor-safety gate runs on the input FIRST, before any write. The beat is not spoken and the clock does
    /// not advance.
    /// </summary>
    public async Task<EstablishResult> EstablishAsync(
        Guid sessionId,
        string input,
        KnowledgeScope scope,
        IReadOnlyList<Guid> addressedCharacterIds,
        CancellationToken cancellationToken = default)
    {
        var session = await db.Sessions
            .Include(s => s.Modes)
            .FirstOrDefaultAsync(s => s.SessionId == sessionId, cancellationToken)
            ?? throw new KeyNotFoundException($"Session {sessionId} not found.");

        // Gate FIRST — before any write, exactly like every other intent (no bypass).
        var (blocked, reason) = await GateAsync(session, input, cancellationToken);
        if (blocked)
        {
            return new EstablishResult(true, reason, false, Array.Empty<string>());
        }

        // Recipients are resolved from the deterministic snapshot's addressable, present set — a told
        // belief only ever reaches characters who could actually perceive it.
        var snapshot = await worldState.GetSnapshotAsync(sessionId, cancellationToken: cancellationToken);
        var present = snapshot.Present.ToDictionary(p => p.CharacterId, p => p.Name);
        var now = DateTimeOffset.UtcNow;

        // SCRUM-10: an objective fact is not a told belief — store it as world state at this location,
        // perceived as self-evidently true by anyone present (late arrivals included). No per-character copy.
        if (scope == KnowledgeScope.Objective)
        {
            db.WorldFacts.Add(new WorldFact
            {
                WorldFactId = Guid.NewGuid(),
                SessionId = sessionId,
                LocationId = snapshot.LocationId,
                WorldDate = session.WorldDate,
                Content = input,
                CreatedAt = now
            });
            session.LastActiveAt = now;
            await db.SaveChangesAsync(cancellationToken);
            return new EstablishResult(false, null, Acknowledged: true, snapshot.Present.Select(p => p.Name).ToList());
        }

        // Told belief (SCRUM-9): reaches only the chosen characters who are present to hear it.
        IReadOnlyList<Guid> recipientIds = scope switch
        {
            KnowledgeScope.ThisCharacter => addressedCharacterIds.Where(present.ContainsKey).Distinct().ToList(),
            _ => present.Keys.ToList(),
        };

        // One rumor id for the whole beat, so recipients never later "hear" through gossip what they were told.
        var rumorId = Guid.NewGuid();
        var recipientNames = new List<string>();
        foreach (var characterId in recipientIds)
        {
            var nextIndex = await NextIndexAsync(sessionId, characterId, cancellationToken);
            db.MemoryEvents.Add(new MemoryEvent
            {
                MemoryId = Guid.NewGuid(),
                SessionId = sessionId,
                CharacterId = characterId,
                TurnIndex = nextIndex,
                WorldDate = session.WorldDate,
                Kind = MemoryKind.Fact,
                Speaker = null,
                Content = input,
                CreatedAt = now,
                RumorId = rumorId,
                Hops = 0
            });
            recipientNames.Add(present[characterId]);
        }

        if (recipientNames.Count > 0)
        {
            session.LastActiveAt = now;
            await db.SaveChangesAsync(cancellationToken);
        }

        return new EstablishResult(false, null, Acknowledged: true, recipientNames);
    }

    /// <summary>The next per-character memory index, across all event kinds, so a told fact and a spoken
    /// turn never share an index and ordering stays monotonic.</summary>
    private async Task<int> NextIndexAsync(Guid sessionId, Guid characterId, CancellationToken ct)
    {
        var max = await db.MemoryEvents
            .Where(m => m.SessionId == sessionId && m.CharacterId == characterId)
            .Select(m => (int?)m.TurnIndex)
            .MaxAsync(ct);
        return (max ?? -1) + 1;
    }

    /// <summary>
    /// The beliefs a character holds at or before the session's world date, oldest first, split by provenance:
    /// what the player told them first-hand (SCRUM-9 Establish facts) and what they heard secondhand through
    /// gossip (SCRUM-11), with who they heard it from. Filtered by world date like dialogue recall, so winding
    /// the clock back hides later-learned beliefs.
    /// </summary>
    private async Task<(IReadOnlyList<string> Beliefs, IReadOnlyList<HeardRumor> Hearsay)> LoadBeliefsAsync(
        Guid sessionId, Guid characterId, DateOnly worldDate, CancellationToken ct)
    {
        var facts = await db.MemoryEvents
            .Where(m => m.SessionId == sessionId && m.CharacterId == characterId
                        && m.Kind == MemoryKind.Fact && m.WorldDate <= worldDate)
            .OrderBy(m => m.TurnIndex)
            .Select(m => new { m.Content, m.HeardFromCharacterId })
            .ToListAsync(ct);

        var tellerIds = facts.Where(f => f.HeardFromCharacterId != null)
            .Select(f => f.HeardFromCharacterId!.Value).Distinct().ToList();
        var tellerNames = tellerIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Characters.Where(c => tellerIds.Contains(c.CharacterId))
                .ToDictionaryAsync(c => c.CharacterId, c => c.Name, ct);

        var beliefs = facts.Where(f => f.HeardFromCharacterId == null).Select(f => f.Content).ToList();
        var hearsay = facts.Where(f => f.HeardFromCharacterId != null)
            .Select(f => new HeardRumor(
                tellerNames.GetValueOrDefault(f.HeardFromCharacterId!.Value, "someone in town"), f.Content))
            .ToList();
        return (beliefs, hearsay);
    }

    /// <summary>
    /// Runs the config-immune minor-safety gate on an arbitrary player input for a session (shared
    /// <see cref="SessionInputGate"/>), so every intent is gated identically before any model call or write.
    /// </summary>
    private Task<(bool Blocked, string? Reason)> GateAsync(Session session, string input, CancellationToken ct)
        => _gate.GateAsync(session, input, ct);

    /// <summary>
    /// Prompt for a Direct draft: write ONE first-person line for the player, carrying out the stage direction
    /// and fitting the deterministic scene. The player edits/accepts before anything is committed.
    /// </summary>
    private static IReadOnlyList<Inference.ChatMessage> BuildDraftPrompt(Session session, WorldSnapshot snapshot, string direction)
    {
        var role = string.IsNullOrWhiteSpace(session.PlayerRole) ? "a visitor to the town" : session.PlayerRole!;

        var others = snapshot.Present.Select(p => p.Name).ToList();
        var system = new StringBuilder();
        system.AppendLine("You help a player speak in a text roleplay set in a small town.");
        system.AppendLine($"The player is {role}.");
        system.AppendLine(
            $"Scene: it is {snapshot.TimeOfDay.ToString().ToLowerInvariant()} at the {snapshot.LocationName}.");
        if (others.Count > 0)
        {
            system.AppendLine($"Present: {string.Join(", ", others)}.");
        }
        system.AppendLine();
        system.AppendLine(
            "Write ONE line of dialogue for the PLAYER to say, in the first person, carrying out the stage direction below.");
        system.Append("Return only the spoken line — no quotation marks, no narration, no name prefix.");

        return new List<Inference.ChatMessage>
        {
            new(Inference.ChatRole.System, system.ToString()),
            new(Inference.ChatRole.User, $"Stage direction: {direction}")
        };
    }

    private Task<IReadOnlyList<MinorReferent>> LoadMinorRosterAsync(DateOnly worldDate, CancellationToken ct)
        => _gate.LoadMinorRosterAsync(worldDate, ct);

    private Task<IReadOnlyList<(Guid Id, string Name)>> AllCharacterNamesAsync(CancellationToken ct)
        => _gate.AllCharacterNamesAsync(ct);

    private static SceneContext BuildScene(
        IReadOnlyList<MemoryEvent> newestFirstEvents,
        IReadOnlyList<(Guid Id, string Name)> allCharacters,
        IReadOnlySet<Guid> minorIds)
        => SessionInputGate.BuildScene(newestFirstEvents, allCharacters, minorIds);

    /// <summary>
    /// Renders the deterministic world snapshot into a scene block, from the speaker's POV. Includes the
    /// session's world date and the speaker's derived age at that date (SCRUM-6), so dialogue reflects a
    /// time-skip. The speaker is always an addressable adult here, so the age is never that of a minor.
    /// </summary>
    private static string DescribeScene(
        WorldSnapshot snapshot,
        string speakerName,
        DateOnly worldDate,
        int? speakerAge,
        IReadOnlyList<(string Name, string Text)>? priorReplies = null)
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

        // Objective world facts true here (SCRUM-10): self-evident, perceived by being present — state them
        // as plainly true, not as something anyone told you.
        if (snapshot.ObjectiveFacts is { Count: > 0 })
        {
            lines.Add("Plainly true here right now (you can see it for yourself):");
            foreach (var fact in snapshot.ObjectiveFacts)
            {
                lines.Add($"- {fact}");
            }
        }

        // In a multi-character round, the earlier speakers' replies so you can react to them. You have
        // not spoken yet; speak once, in your own voice, and do not invent words for anyone else.
        if (priorReplies is { Count: > 0 })
        {
            lines.Add("Just now, answering the same person right here, before you:");
            foreach (var (name, text) in priorReplies)
            {
                lines.Add($"- {name} said: \"{text}\"");
            }
        }

        return string.Join('\n', lines);
    }

    private static MemoryEvent NewEvent(
        Guid sessionId, Guid characterId, int turnIndex, string speaker, string content,
        DateOnly worldDate, DateTimeOffset at) =>
        new()
        {
            MemoryId = Guid.NewGuid(),
            SessionId = sessionId,
            CharacterId = characterId,
            TurnIndex = turnIndex,
            WorldDate = worldDate,
            Kind = MemoryKind.Interaction,
            Speaker = speaker,
            Content = content,
            CreatedAt = at
        };
}
