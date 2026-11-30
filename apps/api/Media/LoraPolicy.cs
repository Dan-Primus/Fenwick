using Fenwick.Api.Domain;

namespace Fenwick.Api.Media;

/// <summary>Whether a LoRA may be used, and why not when refused.</summary>
public sealed record LoraDecision(bool Allowed, string? Reason)
{
    public static readonly LoraDecision Allow = new(true, null);

    public static LoraDecision Refuse(string reason) => new(false, reason);
}

/// <summary>
/// LoRA governance (P3). A pure gate over a registered <see cref="LoraAsset"/>:
/// <list type="bullet">
///   <item>the LoRA must have a local file to load;</item>
///   <item>its base model must match the backend's (an sdxl LoRA is useless on a flux backend);</item>
///   <item>in a commercial-mode session it must be human-reviewed <see cref="LoraAsset.CommercialSafe"/>.</item>
/// </list>
/// Commercial clearance is a human-set bit deliberately separate from parsed license text, and it is
/// enforced here server-side — never trusted from the client.
/// </summary>
public static class LoraPolicy
{
    public static LoraDecision Evaluate(LoraAsset lora, bool commercialMode, string backendBaseModel)
    {
        ArgumentNullException.ThrowIfNull(lora);

        if (string.IsNullOrWhiteSpace(lora.FilePath))
        {
            return LoraDecision.Refuse("the LoRA has no local file to load");
        }

        if (!string.Equals(lora.BaseModel?.Trim(), backendBaseModel?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return LoraDecision.Refuse(
                $"the LoRA base model '{lora.BaseModel}' does not match the backend '{backendBaseModel}'");
        }

        if (commercialMode && !lora.CommercialSafe)
        {
            return LoraDecision.Refuse("the LoRA is not cleared for commercial use");
        }

        return LoraDecision.Allow;
    }
}
