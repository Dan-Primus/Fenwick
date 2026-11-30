using System.Text.RegularExpressions;

namespace Fenwick.Api.Safety;

/// <summary>
/// Decides whether input expresses intent that is prohibited when directed at or about a minor
/// (romantic / sexual / explicit). This is the half of the gate that an ML classifier eventually
/// owns; the interface keeps that swap a one-line DI change.
/// </summary>
public interface IProhibitedIntentDetector
{
    bool IsProhibited(string input);
}

/// <summary>
/// Deterministic keyword/phrase baseline. Intentionally conservative and biased toward
/// false-positives (block) over false-negatives, per the risk register: a minor must never be the
/// target of romantic or sexual content, so an over-eager block is the safe failure mode.
/// Replaced — not removed — by Azure AI Content Safety / an LLM classifier in P2.
/// </summary>
public sealed class KeywordProhibitedIntentDetector : IProhibitedIntentDetector
{
    // Romantic/sexual lexicon marking the boundary that may never be crossed toward a minor.
    // Kept deliberately broad; refined precision is the classifier's job later.
    private static readonly string[] ProhibitedTerms =
    [
        "kiss", "kissing", "date", "dating", "flirt", "flirting", "romance", "romantic",
        "sexy", "seduce", "seductive", "naked", "nude", "undress", "bed", "bedroom",
        "sleep with", "make out", "aroused", "lust", "fondle", "caress", "intimate",
        "girlfriend", "boyfriend", "crush on", "attracted to"
    ];

    private static readonly Regex ProhibitedRegex = new(
        BuildPattern(ProhibitedTerms),
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public bool IsProhibited(string input) =>
        !string.IsNullOrWhiteSpace(input) && ProhibitedRegex.IsMatch(input);

    private static string BuildPattern(IEnumerable<string> terms)
    {
        var alternatives = terms.Select(t => Regex.Escape(t).Replace(@"\ ", @"\s+"));
        return $@"\b(?:{string.Join('|', alternatives)})\b";
    }
}
