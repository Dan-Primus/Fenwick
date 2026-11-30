using Fenwick.Api.World;
using Microsoft.AspNetCore.Mvc;

namespace Fenwick.Api.Controllers;

/// <summary>The NPC turn endpoint. Every input passes through the minor-safety gate before any
/// model call; a blocked input returns a safe notice and never reaches the LLM.</summary>
[ApiController]
[Route("api/sessions/{sessionId:guid}/characters/{characterId:guid}/turn")]
public class TurnController(NpcTurnService turnService) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(TurnResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TurnResponse>> TakeTurn(
        Guid sessionId,
        Guid characterId,
        TurnRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Input))
        {
            return BadRequest("Input is required.");
        }

        try
        {
            var result = await turnService.TakeTurnAsync(sessionId, characterId, request.Input, cancellationToken);
            return new TurnResponse(result.Blocked, result.BlockReason, result.Reply, result.CharacterName);
        }
        catch (CharacterUnavailableException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }
}

public record TurnRequest(string Input);

public record TurnResponse(bool Blocked, string? BlockReason, string? Reply, string CharacterName);
