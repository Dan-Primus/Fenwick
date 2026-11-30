using Fenwick.Api.Domain;

namespace Fenwick.Api.Rating;

/// <summary>The rules derived for one character, before they are persisted.</summary>
public sealed record DerivedRatingRules(
    int? MinAge,
    ContentRating? MinRatingIncl,
    ContentRating? MaxRatingExcl,
    InteractionFloor InteractionFloor,
    bool ReferenceOnly);

/// <summary>
/// The deterministic rule-derivation pipeline (P2, §5.1). A character's <see cref="CharacterRatingRules"/>
/// are a pure function of its <see cref="CharacterType"/> and <see cref="Character.Age"/> — never set
/// freely. This is the single writer of that table, so the interaction floor and the "minors are never
/// live" guarantee cannot be weakened by authoring or configuration. It makes no model call.
///
/// Policy (ratings order G &lt; PG &lt; PG13 &lt; R):
/// <list type="bullet">
///   <item>Locations carry no interaction rules.</item>
///   <item>Adults (18+) are interactable at any session rating; their dialogue ceiling is the session
///   rating itself (floor R imposes no extra cap).</item>
///   <item>Minors — and, safe-by-default, any character whose age is unknown — are locked down:
///   reference-only (never live, rendered, or voiced), dialogue capped at G, and no session rating may
///   interact with them. An unknown age is never treated as a safe adult.</item>
/// </list>
/// </summary>
public static class RatingRuleDeriver
{
    /// <summary>The age at and above which a character is treated as an adult.</summary>
    public const int AdultAge = 18;

    /// <summary>Derives the rules for a character. Returns null for characters that carry none (locations).</summary>
    public static DerivedRatingRules? Derive(CharacterType type, int? age)
    {
        if (type == CharacterType.Location)
        {
            return null;
        }

        // A known adult is the only case that opens interaction. Minors and unknown ages are locked down.
        if (age is >= AdultAge)
        {
            return new DerivedRatingRules(
                MinAge: age,
                MinRatingIncl: null,          // appears at any session rating
                MaxRatingExcl: null,          // no upper bound on interacting session rating
                InteractionFloor: InteractionFloor.R,
                ReferenceOnly: false);
        }

        return new DerivedRatingRules(
            MinAge: age,
            MinRatingIncl: null,              // may be referenced in any session
            MaxRatingExcl: ContentRating.G,   // G and above — i.e. every rating — may not interact
            InteractionFloor: InteractionFloor.G,
            ReferenceOnly: true);
    }

    /// <summary>
    /// Writes the derived rules onto a character, mutating any existing rules in place (so a re-derive
    /// is a clean update, not a duplicate row). Clears rules entirely for characters that carry none.
    /// </summary>
    public static void Apply(Character character)
    {
        ArgumentNullException.ThrowIfNull(character);

        var derived = Derive(character.CharacterType, character.Age);
        if (derived is null)
        {
            character.RatingRules = null;
            return;
        }

        // Leave the key at its default for a freshly created row: EF then tracks it as Added and
        // generates the key on insert. Pre-setting it makes EF take the new row for an existing one
        // and emit an UPDATE that matches nothing.
        var rules = character.RatingRules ??= new CharacterRatingRules
        {
            CharacterId = character.CharacterId
        };

        rules.CharacterId = character.CharacterId;
        rules.MinAge = derived.MinAge;
        rules.MinRatingIncl = derived.MinRatingIncl;
        rules.MaxRatingExcl = derived.MaxRatingExcl;
        rules.InteractionFloor = derived.InteractionFloor;
        rules.ReferenceOnly = derived.ReferenceOnly;
    }
}
