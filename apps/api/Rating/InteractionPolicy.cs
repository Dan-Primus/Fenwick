using Fenwick.Api.Domain;

namespace Fenwick.Api.Rating;

/// <summary>
/// The deterministic enforcement that reads the rules the <see cref="RatingRuleDeriver"/> produced
/// (P2, §5.1 — the second enforcement point). Two pure decisions, shared by the characters listing
/// and the turn path so there is one source of truth:
/// <list type="bullet">
///   <item><see cref="CanInteract"/> — may the player address this character in a session of this rating?</item>
///   <item><see cref="EffectiveRating"/> — what rating is the character's own dialogue held to?</item>
/// </list>
/// Makes no model call.
/// </summary>
public static class InteractionPolicy
{
    /// <summary>
    /// Whether a character may be live/interactive in a session of <paramref name="sessionRating"/>.
    /// Null rules mean an unrestricted NPC (e.g. not yet derived); reference-only characters and
    /// characters outside the session's rating window are never interactive.
    /// </summary>
    public static bool CanInteract(CharacterRatingRules? rules, ContentRating sessionRating)
    {
        if (rules is null)
        {
            return true;
        }

        if (rules.ReferenceOnly)
        {
            return false;
        }

        if (rules.MinRatingIncl is { } min && sessionRating < min)
        {
            return false; // session is milder than the character requires
        }

        if (rules.MaxRatingExcl is { } max && sessionRating >= max)
        {
            return false; // session is at or above the character's exclusive ceiling
        }

        return true;
    }

    /// <summary>
    /// The rating a character's own dialogue is held to: never above the session rating, and never
    /// above the character's own hard floor. So a PG-floored character stays PG even in an R session.
    /// </summary>
    public static ContentRating EffectiveRating(CharacterRatingRules? rules, ContentRating sessionRating)
    {
        if (rules is null)
        {
            return sessionRating;
        }

        var floor = ToRating(rules.InteractionFloor);
        return sessionRating < floor ? sessionRating : floor;
    }

    /// <summary>The floor and the session rating share one ordering (G &lt; PG &lt; PG13 &lt; R).</summary>
    private static ContentRating ToRating(InteractionFloor floor) => floor switch
    {
        InteractionFloor.G => ContentRating.G,
        InteractionFloor.PG => ContentRating.PG,
        InteractionFloor.PG13 => ContentRating.PG13,
        InteractionFloor.R => ContentRating.R,
        _ => ContentRating.G
    };
}
