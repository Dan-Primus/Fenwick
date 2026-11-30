using Fenwick.Api.Media;
using Microsoft.AspNetCore.Mvc;

namespace Fenwick.Api.Controllers;

/// <summary>
/// On-demand character portraits and the fail-closed serve path. Rendering runs the full P3 pipeline
/// (gate → assemble → govern → generate → stage → score); serving returns bytes only for an approved
/// asset.
/// </summary>
[ApiController]
public class ImagesController(CharacterRenderService render, ImageAssetService assets) : ControllerBase
{
    [HttpPost("api/sessions/{sessionId:guid}/characters/{characterId:guid}/portrait")]
    [ProducesResponseType(typeof(PortraitResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<PortraitResponse>> Portrait(
        Guid sessionId, Guid characterId, CancellationToken cancellationToken)
    {
        try
        {
            var result = await render.RenderPortraitAsync(sessionId, characterId, cancellationToken);
            return new PortraitResponse(result.ImageAssetId, result.Status.ToString(), result.Approved);
        }
        catch (RenderRefusedException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
        catch (NotSupportedException ex)
        {
            return StatusCode(StatusCodes.Status501NotImplemented, ex.Message);
        }
        catch (ImageGenerationException ex)
        {
            // The image backend (ComfyUI) failed or was unreachable.
            return StatusCode(StatusCodes.Status502BadGateway, ex.Message);
        }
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

/// <summary>Portrait render result returned to the client.</summary>
public record PortraitResponse(Guid ImageAssetId, string Status, bool Approved);
