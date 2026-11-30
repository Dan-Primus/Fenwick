namespace Fenwick.Api.Inference;

/// <summary>
/// Inference configuration. Local dev points at Ollama's OpenAI-compatible endpoint; the prod
/// swap to OpenRouter is a config change (base URL + model + key), not a code change.
/// </summary>
public sealed class InferenceOptions
{
    public const string SectionName = "Inference";

    /// <summary>OpenAI-compatible base URL (e.g. Ollama's http://localhost:11434/v1).</summary>
    public string BaseUrl { get; set; } = "http://localhost:11434/v1";

    /// <summary>Model used for NPC dialogue.</summary>
    public string Model { get; set; } = "hermes3:8b";

    public double Temperature { get; set; } = 0.8;

    public int MaxTokens { get; set; } = 200;

    /// <summary>Optional API key (required by OpenRouter; unused by local Ollama).</summary>
    public string? ApiKey { get; set; }
}
