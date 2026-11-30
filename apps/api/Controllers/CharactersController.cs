using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Controllers;

/// <summary>Read access to characters. Interactive NPCs only by default — ReferenceOnly minors
/// (and locations) are excluded from anything the player can address.</summary>
[ApiController]
[Route("api/[controller]")]
public class CharactersController(FenwickDbContext db) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<CharacterSummary>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<CharacterSummary>>> List()
    {
        var characters = await db.Characters
            .Where(c => c.CharacterType != CharacterType.Location)
            .Where(c => c.RatingRules == null || !c.RatingRules.ReferenceOnly)
            .OrderBy(c => c.Name)
            .Select(c => new CharacterSummary(c.CharacterId, c.Name, c.CharacterType, c.LockedDescription))
            .ToListAsync();

        return characters;
    }
}

public record CharacterSummary(
    Guid CharacterId,
    string Name,
    CharacterType CharacterType,
    string LockedDescription);
