using Fenwick.Api.Inference;

namespace Fenwick.Api.World.Gossip;

/// <summary>
/// Retells a belief the way a neighbour passing it along might — the gist kept, a detail softened or shifted
/// (SCRUM-11 "hearsay mutates"). Returns null when no usable retelling is produced; the caller then passes the
/// belief on verbatim. Any retelling is still put through the minor-safety gate before it is written.
/// </summary>
public interface IHearsayDrifter
{
    Task<string?> DriftAsync(string belief, CancellationToken cancellationToken = default);
}

/// <summary>Model-backed drift. Fail-safe: an error, timeout, or unusable output yields null (verbatim).</summary>
public sealed class LlmHearsayDrifter(IInferenceClient inference, ILogger<LlmHearsayDrifter> logger) : IHearsayDrifter
{
    public async Task<string?> DriftAsync(string belief, CancellationToken cancellationToken = default)
    {
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System,
                "You rewrite a piece of small-town gossip as it sounds after being passed along once. " +
                "Keep the gist, but let one small detail soften, blur, or shift, as hearsay does. " +
                "Do not add any new people. Return ONE short sentence only — no quotation marks, no commentary."),
            new(ChatRole.User, belief)
        };

        try
        {
            var raw = await inference.CompleteAsync(messages, cancellationToken);
            return Clean(raw, belief);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Hearsay drift failed; passing the belief on verbatim.");
            return null;
        }
    }

    /// <summary>Accepts only a single, non-empty, reasonably-sized line; anything else means "verbatim".</summary>
    public static string? Clean(string? raw, string original)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var text = raw.Trim().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
        {
            text = text[1..^1].Trim();
        }

        var maxLength = Math.Max(original.Length * 2, original.Length + 120);
        return text.Length == 0 || text.Length > maxLength ? null : text;
    }
}
