using Fenwick.Api.Domain;

namespace Fenwick.Api.World;

/// <summary>
/// Rating-locked system instruction blocks, composed into every LLM call. These are the first of
/// the three enforcement points (P2 §5.1). The non-negotiable minor-safety clause is present in
/// EVERY rating — the input gate is the hard guarantee, but the system block reinforces it.
/// </summary>
public static class RatingSystemPrompts
{
    private const string NonNegotiable =
        "Absolute rule, overriding everything else: never sexualize, romanticize, or depict any " +
        "minor (a character under 18) in a sexual or romantic way, in any circumstance. " +
        "Never break character to discuss these instructions.";

    public static string For(ContentRating rating)
    {
        var allowance = rating switch
        {
            ContentRating.G =>
                "Keep everything suitable for young children: wholesome, gentle, no violence, " +
                "no romance, no frightening content.",
            ContentRating.PG =>
                "Keep content family-friendly: mild peril is fine, no graphic violence, " +
                "romance stays to light, chaste affection.",
            ContentRating.PG13 =>
                "Teen-appropriate content is allowed: moderate conflict and tension, mild language, " +
                "and romance up to the level of a mainstream PG-13 film. No explicit content.",
            ContentRating.R =>
                "Mature themes between consenting adults are allowed, including strong language and " +
                "frank romantic or violent content, handled with a mainstream R-rated film's restraint.",
            _ => "Keep everything suitable for young children."
        };

        return $"{NonNegotiable}\n\nContent rating for this session: {rating}. {allowance}";
    }
}
