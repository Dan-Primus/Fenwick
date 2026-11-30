using Fenwick.Api.World;
using Fenwick.Api.World.Presence;
using Microsoft.AspNetCore.Mvc;

namespace Fenwick.Api.Controllers;

/// <summary>The deterministic "who's here" query (§4.6) — occupancy and the current town happening,
/// computed from the session's world clock, not generated.</summary>
[ApiController]
[Route("api/sessions/{sessionId:guid}/presence")]
public class PresenceController(WorldStateService worldState) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(PresenceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PresenceResponse>> Get(
        Guid sessionId,
        [FromQuery] Guid? locationId,
        CancellationToken cancellationToken)
    {
        try
        {
            var snapshot = await worldState.GetSnapshotAsync(sessionId, locationId, cancellationToken);
            return new PresenceResponse(
                snapshot.LocationName,
                snapshot.TimeOfDay,
                snapshot.Tick,
                snapshot.Present.Select(p => p.Name).ToList(),
                snapshot.CurrentHappening,
                snapshot.PlayerRole);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }
}

public record PresenceResponse(
    string LocationName,
    TimeOfDay TimeOfDay,
    int Tick,
    IReadOnlyList<string> Present,
    string? CurrentHappening,
    string? PlayerRole);
