using Fenwick.Api.Media;
using Microsoft.AspNetCore.Mvc;

namespace Fenwick.Api.Controllers;

/// <summary>
/// On-demand character portraits and the fail-closed serve path. Rendering runs the full P3 pipeline
/// (gate → assemble → govern → generate → stage → score); serving returns bytes only for an approved
/// asset.
/// </summary>
[ApiController]
public class ImagesController(
    CharacterRenderService render, RenderJobService renderJobs, ImageAssetService assets) : ControllerBase
{
    /// <summary>
    /// Requests a portrait. Returns an already-approved one immediately (200), or enqueues an async
    /// render job and returns its handle (202) to poll via <see cref="RenderJob"/>. A minor is refused
    /// (403) before any job is created.
    /// </summary>
    [HttpPost("api/sessions/{sessionId:guid}/characters/{characterId:guid}/portrait")]
    [ProducesResponseType(typeof(PortraitRequestResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(PortraitRequestResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PortraitRequestResponse>> Portrait(
        Guid sessionId, Guid characterId, CancellationToken cancellationToken)
    {
        PortraitPreflight preflight;
        try
        {
            preflight = await render.PreflightAsync(sessionId, characterId, cancellationToken);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }

        if (preflight.Refused)
        {
            return StatusCode(StatusCodes.Status403Forbidden, preflight.RefusalReason);
        }

        if (preflight.Ready)
        {
            return Ok(new PortraitRequestResponse(true, preflight.ApprovedImageAssetId, null));
        }

        var job = await renderJobs.EnqueueAsync(sessionId, characterId, cancellationToken);
        return Accepted(new PortraitRequestResponse(false, null, job.RenderJobId));
    }

    /// <summary>Polls an async render job.</summary>
    [HttpGet("api/render-jobs/{renderJobId:guid}")]
    [ProducesResponseType(typeof(RenderJobResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RenderJobResponse>> GetJob(Guid renderJobId, CancellationToken cancellationToken)
    {
        var job = await renderJobs.GetAsync(renderJobId, cancellationToken);
        return job is null
            ? NotFound()
            : new RenderJobResponse(job.Status.ToString(), job.ImageAssetId, job.Error);
    }

    [HttpGet("api/images/{imageAssetId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid imageAssetId, CancellationToken cancellationToken)
    {
        var image = await assets.GetApprovedAsync(imageAssetId, cancellationToken);
        return image is null ? NotFound() : File(image.Bytes, image.MediaType);
    }
}

/// <summary>Response to a portrait request: a ready image, or a job handle to poll.</summary>
public record PortraitRequestResponse(bool Ready, Guid? ImageAssetId, Guid? RenderJobId);

/// <summary>Async render-job status.</summary>
public record RenderJobResponse(string Status, Guid? ImageAssetId, string? Error);
