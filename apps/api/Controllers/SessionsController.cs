using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Sessions;
using Fenwick.Api.World;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Controllers;

/// <summary>
/// The "hello session" endpoint that proves the P0 round-trip: the client creates a session via
/// the API, the API writes it to Postgres, and reads it back. Auth scoping and the full session
/// lifecycle arrive in P1; for now the owner is a placeholder.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class SessionsController(FenwickDbContext db, SessionCloneService cloneService) : ControllerBase
{
    /// <summary>Creates a session (with its mandatory mode record) and returns it.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(SessionResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<SessionResponse>> Create(CreateSessionRequest request)
    {
        var now = DateTimeOffset.UtcNow;
        var session = new Session
        {
            SessionId = Guid.NewGuid(),
            OwnerUserId = DevSeed.PlaceholderOwnerUserId,
            TownId = request.TownId,
            CreatedAt = now,
            LastActiveAt = now,
            // Every session is mode-tracked; there are no un-moded sessions.
            Modes = new SessionModes
            {
                CommercialMode = request.CommercialMode,
                ContentRating = request.ContentRating
            }
        };

        db.Sessions.Add(session);
        await db.SaveChangesAsync();

        var response = SessionResponse.From(session);
        return CreatedAtAction(nameof(GetById), new { sessionId = session.SessionId }, response);
    }

    /// <summary>
    /// Lists the owner's sessions that hold an actual conversation (at least one interaction event),
    /// newest-active first, so the client can offer a "resume a past conversation" list. Empty sessions
    /// — one is created on every page load before anyone says anything — are left out so they don't
    /// clutter the list. Owner is the P1 placeholder for now; real per-user scoping arrives with auth.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<SessionSummaryResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<SessionSummaryResponse>>> List(CancellationToken cancellationToken)
    {
        var owner = DevSeed.PlaceholderOwnerUserId;

        var sessions = await db.Sessions
            .Include(s => s.Modes)
            .AsNoTracking()
            .Where(s => s.OwnerUserId == owner
                && db.MemoryEvents.Any(m => m.SessionId == s.SessionId && m.Kind == MemoryKind.Interaction))
            .OrderByDescending(s => s.LastActiveAt)
            .Take(50)
            .ToListAsync(cancellationToken);

        var ids = sessions.Select(s => s.SessionId).ToList();
        var events = await db.MemoryEvents
            .AsNoTracking()
            .Where(m => ids.Contains(m.SessionId) && m.Kind == MemoryKind.Interaction)
            .Select(m => new { m.SessionId, m.Speaker, m.Content, m.CreatedAt, m.TurnIndex })
            .ToListAsync(cancellationToken);

        var bySession = events.GroupBy(e => e.SessionId).ToDictionary(g => g.Key, g => g.ToList());

        var result = sessions.Select(s =>
        {
            var evs = bySession.TryGetValue(s.SessionId, out var list) ? list : [];
            // Distinct NPCs spoken to, and the number of player turns (one player line per round, even
            // when several characters answered — so group the duplicates by the round's timestamp).
            var participants = evs
                .Where(e => e.Speaker is not null && e.Speaker != Speakers.Player)
                .Select(e => e.Speaker!)
                .Distinct()
                .OrderBy(n => n)
                .ToList();
            var turnCount = evs
                .Where(e => e.Speaker == Speakers.Player)
                .Select(e => e.CreatedAt)
                .Distinct()
                .Count();
            var last = evs
                .OrderByDescending(e => e.CreatedAt)
                .ThenByDescending(e => e.TurnIndex)
                .FirstOrDefault();
            var preview = last is null
                ? null
                : Truncate((last.Speaker == Speakers.Player ? "You: " : $"{last.Speaker}: ") + last.Content, 140);

            return new SessionSummaryResponse(
                s.SessionId,
                s.Modes?.ContentRating ?? ContentRating.G,
                s.Modes?.CommercialMode ?? false,
                s.WorldDate,
                s.CreatedAt,
                s.LastActiveAt,
                turnCount,
                participants,
                preview);
        }).ToList();

        return result;

        static string Truncate(string text, int max) =>
            text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>
    /// Returns the session's conversation as an ordered, de-duplicated transcript so a resumed session
    /// can show what was already said. Each round was written once per character who answered (same
    /// timestamp), so the duplicated player line is collapsed and each reply kept in order. This is the
    /// "what was said" record and is deliberately NOT world-date filtered (unlike a character's recalled
    /// memory) — the player sees the whole history regardless of where the calendar currently sits.
    /// </summary>
    [HttpGet("{sessionId:guid}/transcript")]
    [ProducesResponseType(typeof(TranscriptResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TranscriptResponse>> Transcript(Guid sessionId, CancellationToken cancellationToken)
    {
        if (!await db.Sessions.AnyAsync(s => s.SessionId == sessionId, cancellationToken))
        {
            return NotFound($"Session {sessionId} not found.");
        }

        var events = await db.MemoryEvents
            .AsNoTracking()
            .Where(m => m.SessionId == sessionId && m.Kind == MemoryKind.Interaction)
            .OrderBy(m => m.CreatedAt)
            .ThenBy(m => m.TurnIndex)
            .Select(m => new { m.Speaker, m.Content, m.CreatedAt, m.WorldDate })
            .ToListAsync(cancellationToken);

        var lines = new List<TranscriptLine>();
        foreach (var round in events.GroupBy(e => e.CreatedAt))
        {
            var player = round.FirstOrDefault(e => e.Speaker == Speakers.Player);
            if (player is not null)
            {
                lines.Add(new TranscriptLine(true, null, player.Content, player.WorldDate));
            }
            foreach (var npc in round.Where(e => e.Speaker is not null && e.Speaker != Speakers.Player))
            {
                lines.Add(new TranscriptLine(false, npc.Speaker, npc.Content, npc.WorldDate));
            }
        }

        return new TranscriptResponse(sessionId, lines);
    }

    /// <summary>Reads a session back by id — the other half of the round-trip.</summary>
    [HttpGet("{sessionId:guid}")]
    [ProducesResponseType(typeof(SessionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SessionResponse>> GetById(Guid sessionId)
    {
        var session = await db.Sessions
            .Include(s => s.Modes)
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.SessionId == sessionId);

        return session is null ? NotFound() : SessionResponse.From(session);
    }

    /// <summary>
    /// Sets the session's world date (SCRUM-6): the calendar control's "set / advance" action. The
    /// date is a trusted world input (it drives derived ages, presence, and later events), never a
    /// safety override — the config-immune minor gate is unaffected. Returns the updated session.
    /// </summary>
    [HttpPut("{sessionId:guid}/world-date")]
    [ProducesResponseType(typeof(SessionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SessionResponse>> SetWorldDate(
        Guid sessionId, SetWorldDateRequest request, CancellationToken cancellationToken)
    {
        var session = await db.Sessions
            .Include(s => s.Modes)
            .FirstOrDefaultAsync(s => s.SessionId == sessionId, cancellationToken);
        if (session is null)
        {
            return NotFound($"Session {sessionId} not found.");
        }

        session.WorldDate = request.WorldDate;
        session.LastActiveAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        return SessionResponse.From(session);
    }

    /// <summary>
    /// Forks a session into an independent clone (P5). The clone snapshots the source's modes and
    /// memory and then diverges. The rating may stay or rise, never fall.
    /// </summary>
    [HttpPost("{sessionId:guid}/clone")]
    [ProducesResponseType(typeof(SessionResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SessionResponse>> Clone(
        Guid sessionId, CloneSessionRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var clone = await cloneService.CloneAsync(
                sessionId, request.ContentRating, request.CommercialMode, request.ClonePurpose, cancellationToken);
            return CreatedAtAction(nameof(GetById), new { sessionId = clone.SessionId }, SessionResponse.From(clone));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }
}

/// <summary>Request body for forking a session. All fields optional; omitted ones inherit the source.</summary>
public record CloneSessionRequest(ContentRating? ContentRating, bool? CommercialMode, string? ClonePurpose);

/// <summary>Request body for setting a session's world date (SCRUM-6 calendar control).</summary>
public record SetWorldDateRequest(DateOnly WorldDate);

/// <summary>Request body for creating a session.</summary>
public record CreateSessionRequest(
    Guid? TownId,
    ContentRating ContentRating,
    bool CommercialMode);

/// <summary>A one-line summary of a session for the resume list.</summary>
public record SessionSummaryResponse(
    Guid SessionId,
    ContentRating ContentRating,
    bool CommercialMode,
    DateOnly WorldDate,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastActiveAt,
    int TurnCount,
    IReadOnlyList<string> Participants,
    string? Preview);

/// <summary>One line of a replayed transcript: a player utterance, or one character's reply.</summary>
public record TranscriptLine(bool IsPlayer, string? Speaker, string Content, DateOnly WorldDate);

/// <summary>A session's full conversation, ordered, for replay on resume.</summary>
public record TranscriptResponse(Guid SessionId, IReadOnlyList<TranscriptLine> Lines);

/// <summary>Session view returned to the client.</summary>
public record SessionResponse(
    Guid SessionId,
    string OwnerUserId,
    Guid? TownId,
    ContentRating ContentRating,
    bool CommercialMode,
    DateOnly WorldDate,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastActiveAt)
{
    public static SessionResponse From(Session s) => new(
        s.SessionId,
        s.OwnerUserId,
        s.TownId,
        s.Modes?.ContentRating ?? ContentRating.G,
        s.Modes?.CommercialMode ?? false,
        s.WorldDate,
        s.CreatedAt,
        s.LastActiveAt);
}
