using Fenwick.Api.Media;

namespace Fenwick.Api.Tests.Media;

public class ComfyWorkflowBuilderTests
{
    private static readonly ImageGenerationOptions Options = new()
    {
        Checkpoint = "test.safetensors",
        Steps = 20,
        Width = 512,
        Height = 768
    };

    private static ImagePrompt BasePrompt() =>
        new(Guid.NewGuid(), "a kindly clerk", "child, nsfw", RenderPipeline.BaseModel, null, null);

    private static string? ClassType(System.Text.Json.Nodes.JsonObject graph, string nodeId) =>
        graph[nodeId]?["class_type"]?.GetValue<string>();

    [Fact]
    public void BaseModel_BuildsATxt2ImgGraphWithThePromptsAndSeed()
    {
        var graph = new ComfyWorkflowBuilder().Build(BasePrompt(), Options, seed: 42);

        Assert.Equal("CheckpointLoaderSimple", ClassType(graph, "4"));
        Assert.Equal("KSampler", ClassType(graph, "3"));
        Assert.Equal("SaveImage", ClassType(graph, "9"));

        Assert.Equal("a kindly clerk", graph["6"]!["inputs"]!["text"]!.GetValue<string>());
        Assert.Equal("child, nsfw", graph["7"]!["inputs"]!["text"]!.GetValue<string>());
        Assert.Equal(42L, graph["3"]!["inputs"]!["seed"]!.GetValue<long>());
        Assert.Equal(512, graph["5"]!["inputs"]!["width"]!.GetValue<int>());

        // No LoRA node, and the sampler's model comes straight from the checkpoint.
        Assert.Null(graph["10"]);
        Assert.Equal("4", graph["3"]!["inputs"]!["model"]![0]!.GetValue<string>());
    }

    [Fact]
    public void Lora_SplicesALoraLoaderWithTheResolvedFileName()
    {
        var prompt = new ImagePrompt(Guid.NewGuid(), "pos", "neg", RenderPipeline.Lora, Guid.NewGuid(), null)
        {
            LoraName = "mabel.safetensors"
        };

        var graph = new ComfyWorkflowBuilder().Build(prompt, Options, seed: 1);

        Assert.Equal("LoraLoader", ClassType(graph, "10"));
        Assert.Equal("mabel.safetensors", graph["10"]!["inputs"]!["lora_name"]!.GetValue<string>());

        // Model and CLIP now flow through the LoRA node, not the checkpoint directly.
        Assert.Equal("10", graph["3"]!["inputs"]!["model"]![0]!.GetValue<string>());
        Assert.Equal("10", graph["6"]!["inputs"]!["clip"]![0]!.GetValue<string>());
    }

    [Fact]
    public void LoraPipeline_WithoutAResolvedName_Throws()
    {
        // Pipeline is Lora but governance has not set LoraName — a programming error, caught early.
        var prompt = new ImagePrompt(Guid.NewGuid(), "pos", "neg", RenderPipeline.Lora, Guid.NewGuid(), null);

        Assert.Throws<InvalidOperationException>(() => new ComfyWorkflowBuilder().Build(prompt, Options, seed: 1));
    }

    [Fact]
    public void ReferencePipeline_IsNotYetSupported()
    {
        var prompt = new ImagePrompt(Guid.NewGuid(), "pos", "neg", RenderPipeline.Reference, null, "seed.png");

        Assert.Throws<NotSupportedException>(() => new ComfyWorkflowBuilder().Build(prompt, Options, seed: 1));
    }
}
