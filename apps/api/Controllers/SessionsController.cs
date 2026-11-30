using Fenwick.Api.Data;
using Fenwick.Api.Domain;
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
public class SessionsController(FenwickDbContext db) : ControllerBase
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
}

/// <summary>Request body for creating a session.</summary>
public record CreateSessionRequest(
    Guid? TownId,
    ContentRating ContentRating,
    bool CommercialMode);

/// <summary>Session view returned to the client.</summary>
public record SessionResponse(
    Guid SessionId,
    string OwnerUserId,
    Guid? TownId,
    ContentRating ContentRating,
    bool CommercialMode,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastActiveAt)
{
    public static SessionResponse From(Session s) => new(
        s.SessionId,
        s.OwnerUserId,
        s.TownId,
        s.Modes?.ContentRating ?? ContentRating.G,
        s.Modes?.CommercialMode ?? false,
        s.CreatedAt,
        s.LastActiveAt);
}
