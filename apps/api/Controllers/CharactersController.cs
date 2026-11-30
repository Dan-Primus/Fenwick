using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Rating;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Controllers;

/// <summary>Read access to characters. Interactive NPCs only — locations and reference-only
/// characters are never addressable, and with a session id the roster is admission-filtered to the
/// session's content rating (the same <see cref="InteractionPolicy"/> the turn path enforces).</summary>
[ApiController]
[Route("api/[controller]")]
public class CharactersController(FenwickDbContext db) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<CharacterSummary>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IEnumerable<CharacterSummary>>> List(
        [FromQuery] Guid? sessionId, CancellationToken cancellationToken)
    {
        // Resolve the session rating when scoping to one; absent a session, list all interactive NPCs.
        ContentRating? sessionRating = null;
        if (sessionId is { } id)
        {
            var modes = await db.SessionModes.AsNoTracking()
                .FirstOrDefaultAsync(m => m.SessionId == id, cancellationToken);
            if (modes is null)
            {
                return NotFound($"Session {id} not found.");
            }
            sessionRating = modes.ContentRating;
        }

        var candidates = await db.Characters
            .Include(c => c.RatingRules)
            .Where(c => c.CharacterType != CharacterType.Location)
            .OrderBy(c => c.Name)
            .ToListAsync(cancellationToken);

        // Admission is evaluated in memory so the listing and the turn path share one predicate. When
        // no session is given, fall back to the rating-independent rule (hide reference-only only).
        var visible = candidates
            .Where(c => sessionRating is { } rating
                ? InteractionPolicy.CanInteract(c.RatingRules, rating)
                : c.RatingRules is null || !c.RatingRules.ReferenceOnly)
            .Select(c => new CharacterSummary(c.CharacterId, c.Name, c.CharacterType, c.LockedDescription))
            .ToList();

        return visible;
    }
}

public record CharacterSummary(
    Guid CharacterId,
    string Name,
    CharacterType CharacterType,
    string LockedDescription);
