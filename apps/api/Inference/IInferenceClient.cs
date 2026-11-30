namespace Fenwick.Api.Inference;

public enum ChatRole
{
    System,
    User,
    Assistant
}

/// <summary>One assembled chat message. The server composes these; no raw client string becomes a
/// message without passing through prompt assembly and the safety gate first.</summary>
public sealed record ChatMessage(ChatRole Role, string Content);

/// <summary>Abstraction over the OpenAI-compatible chat endpoint (Ollama in dev, OpenRouter in prod).</summary>
public interface IInferenceClient
{
    Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default);
}
