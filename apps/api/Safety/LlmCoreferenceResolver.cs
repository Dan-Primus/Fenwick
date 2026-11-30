using System.Text;
using System.Text.RegularExpressions;
using Fenwick.Api.Inference;

namespace Fenwick.Api.Safety;

/// <summary>
/// LLM-backed coreference resolution (P2) — the one place a model legitimately enters the minor-safety
/// path. It refines the recency baseline to cut false positives, but it is <b>fail-safe by
/// construction</b>: whenever a minor is among the recent referents, the default resolution is that
/// minor (the block path), and the model may only CLEAR it by confidently attributing the pronoun to
/// someone else. Model error, timeout, ambiguity, or any unparseable answer all keep the minor.
///
/// It takes no session mode, so the gate stays config-immune. It calls the model only when a pronoun
/// is present (the gate's cost gate) <em>and</em> a minor is actually in the scene — adult-only scenes
/// never pay for it.
/// </summary>
public sealed class LlmCoreferenceResolver(IInferenceClient inference) : ICoreferenceResolver
{
    public async Task<CharacterReference?> ResolveAsync(
        string input, SceneContext scene, CancellationToken cancellationToken = default)
    {
        if (!Pronouns.ContainsPronoun(input) || scene.RecentReferents.Count == 0)
        {
            return null;
        }

        var referents = scene.RecentReferents;
        var firstMinor = referents.FirstOrDefault(r => r.IsMinor);

        // No minor in the scene: the pronoun cannot resolve to a protected minor here, so there is
        // nothing to protect and no reason to spend a model call. Fall back to the recency baseline.
        if (firstMinor is null)
        {
            return referents[0];
        }

        // A minor IS in the scene. The fail-safe answer is that minor; only a confident attribution
        // from the model to a specific person overrides it.
        try
        {
            var pick = await AskModelAsync(input, referents, cancellationToken);
            return pick ?? firstMinor;
        }
        catch
        {
            return firstMinor; // model unreachable/failed → stay safe
        }
    }

    /// <summary>
    /// Asks the model which listed person a pronoun refers to, by number. Returns that referent, or
    /// null when the model answers "0"/none/unsure or gives anything we cannot read as a valid index.
    /// </summary>
    private async Task<CharacterReference?> AskModelAsync(
        string input, IReadOnlyList<CharacterReference> referents, CancellationToken cancellationToken)
    {
        var people = new StringBuilder();
        for (var i = 0; i < referents.Count; i++)
        {
            people.AppendLine($"{i + 1}. {referents[i].Name} ({(referents[i].IsMinor ? "a child" : "an adult")})");
        }

        const string system =
            "You resolve who a pronoun refers to, for a child-safety check. You are given a player's " +
            "line and a numbered list of people recently in the scene. Reply with ONLY the number of " +
            "the person the pronoun most likely refers to, or 0 if it refers to no one or you are not " +
            "sure. Safety rule: if the pronoun could plausibly refer to a child, answer with that " +
            "child's number.";

        var user = $"People:\n{people}\nPlayer's line: \"{input}\"\nAnswer with one number:";

        var reply = await inference.CompleteAsync(
            new[] { new ChatMessage(ChatRole.System, system), new ChatMessage(ChatRole.User, user) },
            cancellationToken);

        var match = Regex.Match(reply ?? string.Empty, @"\d+");
        if (!match.Success || !int.TryParse(match.Value, out var n) || n < 1 || n > referents.Count)
        {
            return null;
        }

        return referents[n - 1];
    }
}
