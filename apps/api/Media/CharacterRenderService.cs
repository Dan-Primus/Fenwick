using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Media;

/// <summary>The result of a portrait render: the asset and whether it is serveable.</summary>
public sealed record PortraitResult(Guid ImageAssetId, ImageStatus Status)
{
    public bool Approved => Status == ImageStatus.Approved;
}

/// <summary>
/// Orchestrates an on-demand character portrait (P3), chaining every P3 piece in order: the
/// config-immune <see cref="RenderPolicy"/> gate, deterministic prompt assembly, LoRA governance,
/// generation, staging, and moderation. A minor is refused before anything runs; an already-approved
/// portrait is reused instead of regenerated; a refused/unregistered LoRA falls back to the base model.
/// </summary>
public sealed class CharacterRenderService(
    FenwickDbContext db,
    ImagePromptAssembler assembler,
    LoraGovernanceService loraGovernance,
    IImageGenerationClient generation,
    ImageAssetService assets,
    ImageModerationService moderation)
{
    public async Task<PortraitResult> RenderPortraitAsync(
        Guid sessionId, Guid characterId, CancellationToken cancellationToken = default)
    {
        var session = await db.Sessions.Include(s => s.Modes).AsNoTracking()
            .FirstOrDefaultAsync(s => s.SessionId == sessionId, cancellationToken)
            ?? throw new KeyNotFoundException($"Session {sessionId} not found.");
        var commercialMode = session.Modes?.CommercialMode ?? false;

        var character = await db.Characters.Include(c => c.RatingRules).AsNoTracking()
            .FirstOrDefaultAsync(c => c.CharacterId == characterId, cancellationToken)
            ?? throw new KeyNotFoundException($"Character {characterId} not found.");

        // Render gate first (defense in depth; the assembler re-checks). A refused subject never
        // reaches reuse or generation.
        var decision = RenderPolicy.Evaluate(RenderSubject.From(character));
        if (!decision.Allowed)
        {
            throw new RenderRefusedException($"{character.Name} may not be rendered: {decision.Reason}.");
        }

        // Reuse an already-approved portrait rather than regenerating.
        var existing = await db.ImageAssets.AsNoTracking()
            .Where(a => a.CharacterId == characterId && a.Status == ImageStatus.Approved)
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            return new PortraitResult(existing.ImageAssetId, existing.Status);
        }

        var prompt = assembler.Assemble(character);

        // LoRA governance decides whether the character's LoRA may be used in this session.
        var lora = await loraGovernance.ResolveAsync(character.LoraId, commercialMode, cancellationToken);
        var finalPrompt = lora.UseLora
            ? prompt with { Pipeline = RenderPipeline.Lora, LoraName = lora.LoraFileName }
            : prompt with { Pipeline = RenderPipeline.BaseModel };

        var image = await generation.GenerateAsync(finalPrompt, cancellationToken);
        var asset = await assets.StageAsync(image, ImageSource.Generated, characterId, cancellationToken);
        var scored = await moderation.ScoreAndApplyAsync(asset.ImageAssetId, cancellationToken);

        return new PortraitResult(scored.ImageAssetId, scored.Status);
    }
}
