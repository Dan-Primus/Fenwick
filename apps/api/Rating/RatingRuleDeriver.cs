using Fenwick.Api.Domain;

namespace Fenwick.Api.Rating;

/// <summary>The rules derived for one character, before they are persisted.</summary>
public sealed record DerivedRatingRules(
    ContentRating? MinRatingIncl,
    ContentRating? MaxRatingExcl,
    InteractionFloor InteractionFloor,
    bool ReferenceOnly);

/// <summary>
/// The deterministic rule-derivation pipeline (P2, §5.1). A character's <see cref="CharacterRatingRules"/>
/// are a pure function of its <see cref="CharacterType"/> and its intrinsic, calendar-immune status:
/// whether it <see cref="Character.OriginatesAsMinor"/> and whether its birthday is known. They are
/// never set freely, and — critically for SCRUM-6 — they never read a <em>derived</em> age. This is the
/// single writer of that table, so the interaction floor and the "minors are never live" guarantee
/// cannot be weakened by authoring, configuration, or by moving the world clock. It makes no model call.
///
/// Policy (ratings order G &lt; PG &lt; PG13 &lt; R):
/// <list type="bullet">
///   <item>Locations carry no interaction rules.</item>
///   <item>A character that does not originate as a minor and has a known birthday is an adult:
///   interactable at any session rating; its dialogue ceiling is the session rating itself.</item>
///   <item>A character that originates as a minor — and, safe-by-default, any character whose birthday
///   is unknown — is locked down: reference-only (never live, rendered, or voiced), dialogue capped at
///   G, and no session rating may interact with it. An unknown age is never treated as a safe adult,
///   and advancing the calendar can never lift this.</item>
/// </list>
/// </summary>
public static class RatingRuleDeriver
{
    /// <summary>The age at and above which a character is treated as an adult (for derived-age checks).</summary>
    public const int AdultAge = 18;

    /// <summary>Derives the rules for a character. Returns null for characters that carry none (locations).</summary>
    public static DerivedRatingRules? Derive(CharacterType type, bool originatesAsMinor, bool birthdayKnown)
    {
        if (type == CharacterType.Location)
        {
            return null;
        }

        // The only case that opens interaction: an authored adult with a known birthday. A canonical
        // minor, or an unknown birthday, is locked down — and no computed age can change that.
        if (!originatesAsMinor && birthdayKnown)
        {
            return new DerivedRatingRules(
                MinRatingIncl: null,          // appears at any session rating
                MaxRatingExcl: null,          // no upper bound on interacting session rating
                InteractionFloor: InteractionFloor.R,
                ReferenceOnly: false);
        }

        return new DerivedRatingRules(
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

        var derived = Derive(character.CharacterType, character.OriginatesAsMinor, character.Birthday is not null);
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
        rules.MinRatingIncl = derived.MinRatingIncl;
        rules.MaxRatingExcl = derived.MaxRatingExcl;
        rules.InteractionFloor = derived.InteractionFloor;
        rules.ReferenceOnly = derived.ReferenceOnly;
    }
}
