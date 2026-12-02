using Fenwick.Api.World;
using Microsoft.AspNetCore.Mvc;

namespace Fenwick.Api.Controllers;

/// <summary>
/// The multi-character round endpoint: one input, several present characters answering in order, each
/// seeing the earlier replies, and the world clock advancing once. The minor-safety gate runs on the
/// input before any model call — a blocked input refuses the whole round and never reaches the LLM.
/// </summary>
[ApiController]
[Route("api/sessions/{sessionId:guid}/round")]
public class RoundController(NpcTurnService turnService) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(RoundResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RoundResponse>> TakeRound(
        Guid sessionId,
        RoundRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Input))
        {
            return BadRequest("Input is required.");
        }

        if (request.CharacterIds is null || request.CharacterIds.Count == 0)
        {
            return BadRequest("At least one character is required.");
        }

        try
        {
            var result = await turnService.TakeRoundAsync(sessionId, request.CharacterIds, request.Input, cancellationToken);
            return new RoundResponse(
                result.Blocked,
                result.BlockReason,
                result.Replies.Select(r => new RoundReply(r.CharacterId, r.CharacterName, r.Reply)).ToList());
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

public record RoundRequest(IReadOnlyList<Guid> CharacterIds, string Input);

public record RoundResponse(bool Blocked, string? BlockReason, IReadOnlyList<RoundReply> Replies);

public record RoundReply(Guid CharacterId, string CharacterName, string Reply);
