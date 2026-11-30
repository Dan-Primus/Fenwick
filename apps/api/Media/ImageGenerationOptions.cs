namespace Fenwick.Api.Media;

/// <summary>
/// Image-generation configuration. Local dev points at a ComfyUI instance; a prod swap to a hosted
/// backend is a config change (base URL + checkpoint), not a code change — the same shape as
/// <c>InferenceOptions</c> for text.
/// </summary>
public sealed class ImageGenerationOptions
{
    public const string SectionName = "ImageGeneration";

    /// <summary>ComfyUI HTTP root (its default is port 8188).</summary>
    public string BaseUrl { get; set; } = "http://127.0.0.1:8188";

    /// <summary>Checkpoint file name as ComfyUI sees it. Must match the installed base model.</summary>
    public string Checkpoint { get; set; } = "sd_xl_base_1.0.safetensors";

    /// <summary>Base-model family of the backend (e.g. sdxl/flux/pony). A LoRA may only be used when
    /// its own base model matches this.</summary>
    public string BaseModel { get; set; } = "sdxl";

    public int Steps { get; set; } = 25;

    public double CfgScale { get; set; } = 7.0;

    public string SamplerName { get; set; } = "euler";

    public string Scheduler { get; set; } = "normal";

    public int Width { get; set; } = 768;

    public int Height { get; set; } = 1024;

    /// <summary>LoRA strength applied to both model and CLIP when a character has a LoRA.</summary>
    public double LoraStrength { get; set; } = 0.8;

    /// <summary>How often to poll ComfyUI's history endpoint while a job runs.</summary>
    public int PollIntervalMs { get; set; } = 750;

    /// <summary>Overall wait budget for a single generation before giving up.</summary>
    public int TimeoutSeconds { get; set; } = 180;

    public string FilenamePrefix { get; set; } = "fenwick";
}
