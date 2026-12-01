using Fenwick.Api.Authoring;
using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Rating;
using Fenwick.Api.World;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Controllers;

/// <summary>Read access to characters. Interactive NPCs only — locations and reference-only
/// characters are never addressable. With a session id the roster is admission-filtered to the
/// session's content rating (the same <see cref="InteractionPolicy"/> the turn path enforces) and
/// further narrowed to the characters actually present here and now, so the picker matches both the
/// "who's here" panel and what the turn endpoint will accept.</summary>
[ApiController]
[Route("api/[controller]")]
public class CharactersController(
    FenwickDbContext db,
    WorldStateService worldState,
    AuthoredIdentityService authoredIdentities) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<CharacterSummary>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IEnumerable<CharacterSummary>>> List(
        [FromQuery] Guid? sessionId, CancellationToken cancellationToken)
    {
        // Resolve the session rating and the present roster when scoping to one; absent a session,
        // list all interactive NPCs.
        ContentRating? sessionRating = null;
        HashSet<Guid>? presentIds = null;
        if (sessionId is { } id)
        {
            var modes = await db.SessionModes.AsNoTracking()
                .FirstOrDefaultAsync(m => m.SessionId == id, cancellationToken);
            if (modes is null)
            {
                return NotFound($"Session {id} not found.");
            }
            sessionRating = modes.ContentRating;

            // Only characters present here and now are addressable — the same deterministic snapshot
            // the presence panel and the turn endpoint use.
            var snapshot = await worldState.GetSnapshotAsync(id, cancellationToken: cancellationToken);
            presentIds = snapshot.Present.Select(p => p.CharacterId).ToHashSet();
        }

        var candidates = await db.Characters
            .Include(c => c.RatingRules)
            .Where(c => c.CharacterType != CharacterType.Location)
            .OrderBy(c => c.Name)
            .ToListAsync(cancellationToken);

        // Admission is evaluated in memory so the listing and the turn path share one predicate. When
        // no session is given, fall back to the rating-independent rule (hide reference-only only),
        // and without a session there is no presence context, so no presence filter is applied.
        var visible = candidates
            .Where(c => sessionRating is { } rating
                ? InteractionPolicy.CanInteract(c.RatingRules, rating)
                : c.RatingRules is null || !c.RatingRules.ReferenceOnly)
            .Where(c => presentIds is null || presentIds.Contains(c.CharacterId))
            .Select(c => new CharacterSummary(c.CharacterId, c.Name, c.CharacterType, c.LockedDescription))
            .ToList();

        return visible;
    }

    /// <summary>
    /// Authors a deliberate adult identity for a canonical minor (SCRUM-6): creates a new, distinct
    /// adult character with its own description and seed image, recorded against the origin. The origin
    /// minor is never modified and stays reference-only. This is an authoring action, not a player one.
    /// </summary>
    [HttpPost("{characterId:guid}/adult-identity")]
    [ProducesResponseType(typeof(CharacterSummary), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CharacterSummary>> AuthorAdultIdentity(
        Guid characterId, AuthorAdultIdentityRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var adult = await authoredIdentities.CreateAdultIdentityAsync(
                characterId,
                request.Name,
                request.LockedDescription,
                request.Age,
                request.Note,
                DevSeed.PlaceholderOwnerUserId,
                cancellationToken);

            var summary = new CharacterSummary(
                adult.CharacterId, adult.Name, adult.CharacterType, adult.LockedDescription);

            return CreatedAtAction(nameof(List), new { }, summary);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
        catch (AuthoredIdentityException ex)
        {
            return BadRequest(ex.Message);
        }
    }
}

/// <summary>Request to author an adult identity for a canonical minor (SCRUM-6).</summary>
public record AuthorAdultIdentityRequest(string Name, string LockedDescription, int Age, string? Note);

public record CharacterSummary(
    Guid CharacterId,
    string Name,
    CharacterType CharacterType,
    string LockedDescription);
