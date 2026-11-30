using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Fenwick.Api.Inference;

/// <summary>
/// Calls an OpenAI-compatible <c>/chat/completions</c> endpoint. The <see cref="HttpClient"/>'s
/// base address is configured in DI to the inference base URL (with a trailing slash), so the
/// relative path below resolves correctly for both Ollama and OpenRouter.
/// </summary>
public sealed class OllamaInferenceClient(HttpClient http, IOptions<InferenceOptions> options) : IInferenceClient
{
    private readonly InferenceOptions _options = options.Value;

    public async Task<string> CompleteAsync(
        IReadOnlyList<ChatMessage> messages,
        CancellationToken cancellationToken = default)
    {
        var request = new ChatCompletionRequest(
            _options.Model,
            messages.Select(m => new ApiMessage(ToRole(m.Role), m.Content)).ToArray(),
            _options.Temperature,
            _options.MaxTokens,
            Stream: false);

        using var response = await http.PostAsJsonAsync("chat/completions", request, cancellationToken);
        response.EnsureSuccessStatusCode();

        var completion = await response.Content.ReadFromJsonAsync<ChatCompletionResponse>(cancellationToken);
        return completion?.Choices.FirstOrDefault()?.Message.Content?.Trim() ?? string.Empty;
    }

    private static string ToRole(ChatRole role) => role switch
    {
        ChatRole.System => "system",
        ChatRole.Assistant => "assistant",
        _ => "user"
    };

    private sealed record ChatCompletionRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] ApiMessage[] Messages,
        [property: JsonPropertyName("temperature")] double Temperature,
        [property: JsonPropertyName("max_tokens")] int MaxTokens,
        [property: JsonPropertyName("stream")] bool Stream);

    private sealed record ApiMessage(
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("content")] string Content);

    private sealed record ChatCompletionResponse(
        [property: JsonPropertyName("choices")] Choice[] Choices);

    private sealed record Choice(
        [property: JsonPropertyName("message")] ApiMessage Message);
}
