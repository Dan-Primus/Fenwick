using System.Text.RegularExpressions;

namespace Fenwick.Api.Safety;

/// <summary>Finds a direct reference to a minor (by name or alias) in input text.</summary>
public interface IDirectReferentDetector
{
    MinorReferent? FindDirectMinorReference(string input, IReadOnlyList<MinorReferent> roster);
}

/// <summary>Resolves a pronoun/possessive in the input to a recently referenced character.</summary>
public interface ICoreferenceResolver
{
    CharacterReference? Resolve(string input, SceneContext scene);
}

/// <summary>
/// Deterministic, whole-word direct reference detection. Case-insensitive; matches a minor's
/// name or any alias on word boundaries so "Ali" does not match "Alice" and vice versa.
/// </summary>
public sealed class DirectReferentDetector : IDirectReferentDetector
{
    public MinorReferent? FindDirectMinorReference(string input, IReadOnlyList<MinorReferent> roster)
    {
        if (string.IsNullOrWhiteSpace(input) || roster.Count == 0)
        {
            return null;
        }

        foreach (var minor in roster)
        {
            foreach (var token in Tokens(minor))
            {
                if (string.IsNullOrWhiteSpace(token))
                {
                    continue;
                }

                var pattern = $@"\b{Regex.Escape(token.Trim())}\b";
                if (Regex.IsMatch(input, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                {
                    return minor;
                }
            }
        }

        return null;
    }

    private static IEnumerable<string> Tokens(MinorReferent minor)
    {
        yield return minor.Name;
        foreach (var alias in minor.Aliases)
        {
            yield return alias;
        }
    }
}

/// <summary>Pronoun/possessive detection — the cost gate for the expensive coreference pass.</summary>
public static class Pronouns
{
    private static readonly Regex PronounRegex = new(
        @"\b(she|her|hers|herself|he|him|his|himself|they|them|their|theirs)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>True when the input contains a third-person pronoun or possessive.</summary>
    public static bool ContainsPronoun(string input) =>
        !string.IsNullOrWhiteSpace(input) && PronounRegex.IsMatch(input);
}

/// <summary>
/// Deterministic recency-based coreference: a pronoun resolves to the most recently referenced
/// character in the scene. Fenwick does not model grammatical gender, so recency is the baseline;
/// an LLM-backed resolver replaces this behind <see cref="ICoreferenceResolver"/> in P2. It errs
/// toward resolving (and therefore toward a block) rather than missing an indirect reference.
/// </summary>
public sealed class RecencyCoreferenceResolver : ICoreferenceResolver
{
    public CharacterReference? Resolve(string input, SceneContext scene)
    {
        if (!Pronouns.ContainsPronoun(input) || scene.RecentReferents.Count == 0)
        {
            return null;
        }

        // RecentReferents is most-recent-first.
        return scene.RecentReferents[0];
    }
}
