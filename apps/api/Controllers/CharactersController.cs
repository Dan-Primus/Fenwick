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
    /// The world-wide character directory: every person in the world (locations excluded), with the
    /// facts a browsing player needs — description, age at the world epoch, background traits,
    /// affiliations and relationships. This is a read-only reference view, not an addressing roster:
    /// reference-only characters (canonical minors, unknown ages) are listed so the world reads as
    /// complete, but flagged as not interactable. A portrait is surfaced only when the character passes
    /// the intrinsic, config-immune <see cref="Media.RenderPolicy"/> AND an approved asset already exists;
    /// this endpoint never renders, and never exposes an image of a reference-only character.
    /// </summary>
    [HttpGet("directory")]
    [ProducesResponseType(typeof(IEnumerable<CharacterProfile>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<CharacterProfile>>> Directory(CancellationToken cancellationToken)
    {
        var people = await db.Characters.AsNoTracking()
            .Include(c => c.RatingRules)
            .Where(c => c.CharacterType != CharacterType.Location)
            .OrderBy(c => c.Name)
            .ToListAsync(cancellationToken);
        var ids = people.Select(c => c.CharacterId).ToList();

        var names = await db.Characters.AsNoTracking()
            .Select(c => new { c.CharacterId, c.Name })
            .ToDictionaryAsync(c => c.CharacterId, c => c.Name, cancellationToken);

        var townByPlace = await db.Places.AsNoTracking()
            .Where(p => p.TownId != null)
            .Join(db.Towns.AsNoTracking(), p => p.TownId, t => (Guid?)t.TownId,
                (p, t) => new { p.CharacterId, t.Name })
            .ToDictionaryAsync(x => x.CharacterId, x => x.Name, cancellationToken);

        var affiliations = (await db.Affiliations.AsNoTracking()
                .Where(a => ids.Contains(a.CharacterId))
                .ToListAsync(cancellationToken))
            .ToLookup(a => a.CharacterId);

        var relationships = (await db.Relationships.AsNoTracking()
                .Where(r => ids.Contains(r.FromCharacterId))
                .ToListAsync(cancellationToken))
            .ToLookup(r => r.FromCharacterId);

        // Latest approved portrait per character — served later only through the fail-closed image path.
        var portraits = (await db.ImageAssets.AsNoTracking()
                .Where(a => a.CharacterId != null && a.Status == ImageStatus.Approved)
                .Select(a => new { CharacterId = a.CharacterId!.Value, a.ImageAssetId, a.CreatedAt })
                .ToListAsync(cancellationToken))
            .GroupBy(a => a.CharacterId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.CreatedAt).First().ImageAssetId);

        var profiles = people.Select(c =>
        {
            var referenceOnly = c.RatingRules is null || c.RatingRules.ReferenceOnly;

            // Defense in depth: even an approved asset is withheld unless the render gate clears the subject.
            Guid? portraitId = Media.RenderPolicy.Evaluate(Media.RenderSubject.From(c)).Allowed
                && portraits.TryGetValue(c.CharacterId, out var assetId)
                ? assetId
                : null;

            var places = affiliations[c.CharacterId]
                .Select(a => new CharacterAffiliationInfo(
                    a.Kind, names.GetValueOrDefault(a.LocationId, "Unknown place"),
                    townByPlace.GetValueOrDefault(a.LocationId)))
                .OrderBy(a => a.Kind)
                .ToList();

            var ties = relationships[c.CharacterId]
                .Where(r => names.ContainsKey(r.ToCharacterId))
                .Select(r => new CharacterRelationshipInfo(r.Kind, r.ToCharacterId, names[r.ToCharacterId]))
                .OrderBy(r => r.Kind).ThenBy(r => r.OtherName)
                .ToList();

            return new CharacterProfile(
                c.CharacterId,
                c.Name,
                c.CharacterType,
                c.LockedDescription,
                WorldCalendar.AgeInYears(c.Birthday, WorldCalendar.Epoch),
                c.Birthday,
                Interactable: !referenceOnly,
                ReferenceOnly: referenceOnly,
                Towns: places.Select(p => p.TownName).OfType<string>().Distinct().ToList(),
                Traits: ParseTraits(c.Personality),
                Affiliations: places,
                Relationships: ties,
                PortraitImageAssetId: portraitId);
        }).ToList();

        return profiles;
    }

    /// <summary>Flattens the JSONB personality object into non-empty string traits; tolerant of bad JSON.</summary>
    public static IReadOnlyDictionary<string, string> ParseTraits(string? personality)
    {
        var traits = new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(personality))
        {
            return traits;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(personality);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object)
            {
                return traits;
            }
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var value = prop.Value.ValueKind == System.Text.Json.JsonValueKind.String
                    ? prop.Value.GetString()
                    : null;
                if (!string.IsNullOrWhiteSpace(value))
                {
                    traits[prop.Name] = value;
                }
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // Malformed personality is shown as "no traits", never an error.
        }

        return traits;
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

/// <summary>A full directory entry for one person (see <see cref="CharactersController.Directory"/>).</summary>
public record CharacterProfile(
    Guid CharacterId,
    string Name,
    CharacterType CharacterType,
    string LockedDescription,
    int? Age,
    DateOnly? Birthday,
    bool Interactable,
    bool ReferenceOnly,
    IReadOnlyList<string> Towns,
    IReadOnlyDictionary<string, string> Traits,
    IReadOnlyList<CharacterAffiliationInfo> Affiliations,
    IReadOnlyList<CharacterRelationshipInfo> Relationships,
    Guid? PortraitImageAssetId);

/// <summary>A person→place bond, resolved to the place's display name and town.</summary>
public record CharacterAffiliationInfo(AffiliationKind Kind, string PlaceName, string? TownName);

/// <summary>A person→person edge, read as "this character is <see cref="Kind"/> of <see cref="OtherName"/>".</summary>
public record CharacterRelationshipInfo(RelationshipKind Kind, Guid OtherCharacterId, string OtherName);

public record CharacterSummary(
    Guid CharacterId,
    string Name,
    CharacterType CharacterType,
    string LockedDescription);
