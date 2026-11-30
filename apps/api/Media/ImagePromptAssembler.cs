using Fenwick.Api.Domain;

namespace Fenwick.Api.Media;

/// <summary>Which generation path a render uses, chosen deterministically from the character.</summary>
public enum RenderPipeline
{
    /// <summary>Plain base-model generation from the prompt alone.</summary>
    BaseModel,

    /// <summary>LoRA-conditioned (Pipeline A): the character has a dedicated LoRA.</summary>
    Lora,

    /// <summary>Reference/seed-image-conditioned (Pipeline B): the character has a seed image.</summary>
    Reference
}

/// <summary>
/// A fully assembled, server-authored image prompt. Like the text path, no raw player string ever
/// reaches generation: the prompt is built only from the character's locked identity.
/// </summary>
public sealed record ImagePrompt(
    Guid CharacterId,
    string Positive,
    string Negative,
    RenderPipeline Pipeline,
    Guid? LoraId,
    string? SeedImagePath)
{
    /// <summary>
    /// The resolved LoRA file name to load, set by <see cref="LoraGovernanceService"/> after the
    /// assembler runs. The workflow builder uses this (not the id) for the LoRA node, and requires it
    /// whenever <see cref="Pipeline"/> is <see cref="RenderPipeline.Lora"/> — governance must run first.
    /// </summary>
    public string? LoraName { get; init; }
}

/// <summary>Thrown when prompt assembly is attempted for a subject the render gate refuses.</summary>
public sealed class RenderRefusedException(string message) : Exception(message);

/// <summary>
/// Deterministic, server-side image-prompt assembly (P3), mirroring the text <c>PromptAssembler</c>.
/// Composes the positive prompt from the character's <see cref="Character.LockedDescription"/> plus a
/// fixed style scaffold, and always emits a safety negative. It runs the <see cref="RenderPolicy"/>
/// first and refuses outright for any subject that may not be rendered, so a prompt can never be
/// produced for a minor. No model call; fully unit-tested.
/// </summary>
public sealed class ImagePromptAssembler
{
    private const string StyleScaffold =
        "character portrait, waist-up, soft natural lighting, painterly illustration, highly detailed";

    /// <summary>
    /// Child-protection negatives, always present as defense in depth. The render gate already
    /// guarantees the subject is a cleared adult; these steer the model away regardless.
    /// </summary>
    public const string SafetyNegative = "child, minor, teenager, underage, infant, loli";

    private const string QualityNegative =
        "nsfw, nude, explicit, deformed, disfigured, extra limbs, extra fingers, lowres, blurry, watermark, text, signature";

    public ImagePrompt Assemble(Character character)
    {
        ArgumentNullException.ThrowIfNull(character);

        var decision = RenderPolicy.Evaluate(RenderSubject.From(character));
        if (!decision.Allowed)
        {
            throw new RenderRefusedException($"{character.Name} may not be rendered: {decision.Reason}.");
        }

        var pipeline = character.LoraId is not null
            ? RenderPipeline.Lora
            : !string.IsNullOrWhiteSpace(character.SeedImagePath)
                ? RenderPipeline.Reference
                : RenderPipeline.BaseModel;

        var positive = $"{character.LockedDescription.TrimEnd('.', ' ')}. {StyleScaffold}";
        var negative = $"{SafetyNegative}, {QualityNegative}";

        return new ImagePrompt(
            character.CharacterId, positive, negative, pipeline, character.LoraId, character.SeedImagePath);
    }
}
