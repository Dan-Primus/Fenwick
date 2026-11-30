using System.Text.Json.Nodes;

namespace Fenwick.Api.Media;

/// <summary>
/// Builds a ComfyUI API-format workflow graph (a map of node id → {class_type, inputs}) from a
/// server-authored <see cref="ImagePrompt"/>. Pure and deterministic given a seed, so it is fully
/// unit-tested without a running backend. Supports the base-model and LoRA (Pipeline A) paths, both
/// txt2img; the reference/seed-image path (Pipeline B) lands with seed-image upload in a later step.
/// </summary>
public sealed class ComfyWorkflowBuilder
{
    public JsonObject Build(ImagePrompt prompt, ImageGenerationOptions options, long seed)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentNullException.ThrowIfNull(options);

        if (prompt.Pipeline == RenderPipeline.Reference)
        {
            throw new NotSupportedException(
                "The reference (seed-image) pipeline is not yet supported by the ComfyUI client.");
        }

        var graph = new JsonObject
        {
            ["4"] = Node("CheckpointLoaderSimple", new JsonObject { ["ckpt_name"] = options.Checkpoint })
        };

        // The model/CLIP come straight from the checkpoint, unless a LoRA is spliced in between.
        var modelNode = "4";
        var modelIndex = 0;
        var clipNode = "4";
        var clipIndex = 1;

        if (prompt.Pipeline == RenderPipeline.Lora)
        {
            var loraName = prompt.LoraName
                ?? throw new InvalidOperationException(
                    "A LoRA-pipeline prompt needs a resolved LoraName — run LoRA governance first.");

            graph["10"] = Node("LoraLoader", new JsonObject
            {
                ["lora_name"] = loraName,
                ["strength_model"] = options.LoraStrength,
                ["strength_clip"] = options.LoraStrength,
                ["model"] = Link("4", 0),
                ["clip"] = Link("4", 1)
            });
            modelNode = "10";
            modelIndex = 0;
            clipNode = "10";
            clipIndex = 1;
        }

        graph["6"] = Node("CLIPTextEncode", new JsonObject
        {
            ["text"] = prompt.Positive,
            ["clip"] = Link(clipNode, clipIndex)
        });
        graph["7"] = Node("CLIPTextEncode", new JsonObject
        {
            ["text"] = prompt.Negative,
            ["clip"] = Link(clipNode, clipIndex)
        });
        graph["5"] = Node("EmptyLatentImage", new JsonObject
        {
            ["width"] = options.Width,
            ["height"] = options.Height,
            ["batch_size"] = 1
        });
        graph["3"] = Node("KSampler", new JsonObject
        {
            ["seed"] = seed,
            ["steps"] = options.Steps,
            ["cfg"] = options.CfgScale,
            ["sampler_name"] = options.SamplerName,
            ["scheduler"] = options.Scheduler,
            ["denoise"] = 1.0,
            ["model"] = Link(modelNode, modelIndex),
            ["positive"] = Link("6", 0),
            ["negative"] = Link("7", 0),
            ["latent_image"] = Link("5", 0)
        });
        graph["8"] = Node("VAEDecode", new JsonObject
        {
            ["samples"] = Link("3", 0),
            ["vae"] = Link("4", 2)
        });
        graph["9"] = Node("SaveImage", new JsonObject
        {
            ["filename_prefix"] = options.FilenamePrefix,
            ["images"] = Link("8", 0)
        });

        return graph;
    }

    private static JsonObject Node(string classType, JsonObject inputs) =>
        new() { ["class_type"] = classType, ["inputs"] = inputs };

    /// <summary>A ComfyUI node input wired to another node's output: [nodeId, outputIndex].</summary>
    private static JsonArray Link(string nodeId, int outputIndex) => new() { nodeId, outputIndex };
}
