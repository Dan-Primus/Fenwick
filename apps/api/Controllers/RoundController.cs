using Fenwick.Api.Domain;
using Fenwick.Api.World;
using Fenwick.Api.World.Gossip;
using Microsoft.AspNetCore.Mvc;

namespace Fenwick.Api.Controllers;

/// <summary>
/// The turn endpoint (SCRUM-8). One input, carried out according to its <see cref="TurnIntent"/>:
/// <list type="bullet">
/// <item><b>Say</b> (default): a multi-character round — the selected present characters answer in order,
/// each seeing the earlier replies, and the world clock advances once.</item>
/// <item><b>Direct</b>: the model drafts the player's own line and returns it for the player to edit; it
/// writes nothing and commits nothing (the player re-sends it as Say).</item>
/// <item><b>Establish</b>: a world/story beat — recognized but not spoken (full handling is a later story).</item>
/// </list>
/// The minor-safety gate runs on the input before any model call or write, for every intent.
/// </summary>
[ApiController]
[Route("api/sessions/{sessionId:guid}/round")]
public class RoundController(
    NpcTurnService turnService,
    GossipService gossip,
    ILogger<RoundController> logger) : ControllerBase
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

        try
        {
            switch (request.Intent)
            {
                case TurnIntent.Direct:
                {
                    var draft = await turnService.DraftPlayerLineAsync(sessionId, request.Input, cancellationToken);
                    return new RoundResponse(draft.Blocked, draft.BlockReason, TurnIntent.Direct, [], draft.Draft, []);
                }

                case TurnIntent.Establish:
                {
                    if (request.Scope == KnowledgeScope.ThisCharacter
                        && (request.CharacterIds is null || request.CharacterIds.Count == 0))
                    {
                        return BadRequest("Establishing to this character needs a character selected.");
                    }

                    var beat = await turnService.EstablishAsync(
                        sessionId, request.Input, request.Scope, request.CharacterIds ?? [], cancellationToken);
                    return new RoundResponse(beat.Blocked, beat.BlockReason, TurnIntent.Establish, [], null, beat.Recipients);
                }

                case TurnIntent.Say:
                default:
                {
                    if (request.CharacterIds is null || request.CharacterIds.Count == 0)
                    {
                        return BadRequest("At least one character is required.");
                    }

                    var result = await turnService.TakeRoundAsync(
                        sessionId, request.CharacterIds, request.Input, cancellationToken);

                    // If the clock moved this round, word travels one step (SCRUM-11). Idle chatter holds the
                    // clock (SCRUM-13), so nothing spreads. The round is already committed; a gossip failure
                    // must never fail the player's turn.
                    if (!result.Blocked && result.Clock is { Kind: not ClockAdvanceKind.Hold })
                    {
                        await RunGossipTickAsync(sessionId, cancellationToken);
                    }

                    return new RoundResponse(
                        result.Blocked,
                        result.BlockReason,
                        TurnIntent.Say,
                        result.Replies.Select(r => new RoundReply(r.CharacterId, r.CharacterName, r.Reply)).ToList(),
                        null,
                        [],
                        result.Clock);
                }
            }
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

    private async Task RunGossipTickAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        try
        {
            await gossip.RunTickAsync(sessionId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Gossip tick failed for session {SessionId}; the round itself succeeded.", sessionId);
        }
    }
}

/// <summary>
/// A turn request. <see cref="Intent"/> defaults to <see cref="TurnIntent.Say"/> when omitted;
/// <see cref="Scope"/> applies only to Establish and defaults to everyone present.
/// </summary>
public record RoundRequest(
    IReadOnlyList<Guid> CharacterIds,
    string Input,
    TurnIntent Intent = TurnIntent.Say,
    KnowledgeScope Scope = KnowledgeScope.EveryonePresent);

/// <summary>
/// A turn result. <see cref="Replies"/> is populated for Say; <see cref="Draft"/> for Direct; for Establish
/// <see cref="Recipients"/> names the characters who learned the beat. <see cref="Intent"/> echoes what ran.
/// <see cref="Clock"/> (Say only) says how the world clock moved: held, ticked, or jumped on a time cue (SCRUM-13).
/// </summary>
public record RoundResponse(
    bool Blocked,
    string? BlockReason,
    TurnIntent Intent,
    IReadOnlyList<RoundReply> Replies,
    string? Draft,
    IReadOnlyList<string> Recipients,
    ClockChange? Clock = null);

public record RoundReply(Guid CharacterId, string CharacterName, string Reply);
