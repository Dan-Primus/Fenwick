using Fenwick.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fenwick.Api.Media;

/// <summary>
/// The outcome of resolving a character's LoRA for a render. Either a LoRA file to load, or a
/// fall-back to base-model generation (with the reason) — resolution never fails the render, it just
/// drops the LoRA when governance refuses it.
/// </summary>
public sealed record LoraResolution(bool UseLora, string? LoraFileName, string Reason)
{
    public static readonly LoraResolution None = new(false, null, "character has no LoRA; using the base model");

    public static LoraResolution Use(string loraFileName) => new(true, loraFileName, "LoRA approved");

    public static LoraResolution FallBack(string reason) => new(false, null, $"using the base model: {reason}");
}

/// <summary>
/// Resolves whether a character's LoRA may be used for a render in a given session, applying
/// <see cref="LoraPolicy"/> against the registered <see cref="Domain.LoraAsset"/> and the configured
/// backend base model. A refused or unregistered LoRA falls back to base-model generation rather than
/// failing, so an image is still produced — just without the disallowed LoRA.
/// </summary>
public sealed class LoraGovernanceService(FenwickDbContext db, IOptions<ImageGenerationOptions> options)
{
    private readonly ImageGenerationOptions _options = options.Value;

    public async Task<LoraResolution> ResolveAsync(
        Guid? loraId, bool commercialMode, CancellationToken cancellationToken = default)
    {
        if (loraId is not { } id)
        {
            return LoraResolution.None;
        }

        var lora = await db.LoraAssets.AsNoTracking()
            .FirstOrDefaultAsync(l => l.LoraId == id, cancellationToken);
        if (lora is null)
        {
            return LoraResolution.FallBack($"LoRA {id} is not registered");
        }

        var decision = LoraPolicy.Evaluate(lora, commercialMode, _options.BaseModel);
        return decision.Allowed
            ? LoraResolution.Use(lora.FilePath!)
            : LoraResolution.FallBack(decision.Reason!);
    }
}
