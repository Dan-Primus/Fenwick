using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace Fenwick.Api.Media;

/// <summary>
/// Drives ComfyUI over its HTTP API: submit the assembled workflow to <c>/prompt</c>, poll
/// <c>/history/{id}</c> until the job yields an image, then fetch the bytes from <c>/view</c>. The
/// <see cref="HttpClient"/>'s base address is configured in DI (trailing slash), so the relative
/// paths below resolve for any ComfyUI host.
/// </summary>
public sealed class ComfyUiImageGenerationClient(
    HttpClient http,
    IOptions<ImageGenerationOptions> options,
    ComfyWorkflowBuilder workflowBuilder) : IImageGenerationClient
{
    private readonly ImageGenerationOptions _options = options.Value;

    public async Task<GeneratedImage> GenerateAsync(ImagePrompt prompt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prompt);

        var seed = Random.Shared.NextInt64(0, long.MaxValue);
        // Build first — a NotSupported pipeline must surface as-is, not as a backend error.
        var graph = workflowBuilder.Build(prompt, _options, seed);

        try
        {
            var promptId = await SubmitAsync(graph, cancellationToken);
            return await PollForImageAsync(promptId, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ImageGenerationException("ComfyUI is unreachable.", ex);
        }
    }

    private async Task<string> SubmitAsync(JsonObject graph, CancellationToken cancellationToken)
    {
        var body = new JsonObject { ["prompt"] = graph, ["client_id"] = Guid.NewGuid().ToString("N") };

        using var response = await http.PostAsJsonAsync("prompt", body, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new ImageGenerationException(
                $"ComfyUI rejected the workflow (HTTP {(int)response.StatusCode}): {Truncate(detail)}");
        }

        var json = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
        return json?["prompt_id"]?.GetValue<string>()
            ?? throw new ImageGenerationException("ComfyUI did not return a prompt_id.");
    }

    private async Task<GeneratedImage> PollForImageAsync(string promptId, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(_options.TimeoutSeconds);

        while (DateTimeOffset.UtcNow < deadline)
        {
            using var response = await http.GetAsync($"history/{promptId}", cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                var json = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
                if (TryExtractImageRef(json, promptId) is { } reference)
                {
                    return await FetchAsync(reference, promptId, cancellationToken);
                }
            }

            await Task.Delay(_options.PollIntervalMs, cancellationToken);
        }

        throw new ImageGenerationException(
            $"ComfyUI did not produce an image within {_options.TimeoutSeconds}s.");
    }

    /// <summary>Walks history[promptId].outputs for the first node that produced an image.</summary>
    private static ComfyImageRef? TryExtractImageRef(JsonObject? history, string promptId)
    {
        if (history?[promptId]?["outputs"] is not JsonObject outputs)
        {
            return null;
        }

        foreach (var node in outputs)
        {
            if (node.Value?["images"] is JsonArray images && images.Count > 0 && images[0] is JsonObject image)
            {
                var filename = image["filename"]?.GetValue<string>();
                if (!string.IsNullOrEmpty(filename))
                {
                    return new ComfyImageRef(
                        filename,
                        image["subfolder"]?.GetValue<string>() ?? string.Empty,
                        image["type"]?.GetValue<string>() ?? "output");
                }
            }
        }

        return null;
    }

    private async Task<GeneratedImage> FetchAsync(
        ComfyImageRef reference, string promptId, CancellationToken cancellationToken)
    {
        var url = $"view?filename={Uri.EscapeDataString(reference.Filename)}"
                  + $"&subfolder={Uri.EscapeDataString(reference.Subfolder)}"
                  + $"&type={Uri.EscapeDataString(reference.Type)}";

        using var response = await http.GetAsync(url, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new ImageGenerationException(
                $"ComfyUI returned no image for {reference.Filename} (HTTP {(int)response.StatusCode}).");
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var mediaType = response.Content.Headers.ContentType?.MediaType ?? "image/png";
        return new GeneratedImage(bytes, mediaType, $"{promptId}:{reference.Filename}");
    }

    private static string Truncate(string value) =>
        value.Length <= 300 ? value : value[..300];

    private sealed record ComfyImageRef(string Filename, string Subfolder, string Type);
}
