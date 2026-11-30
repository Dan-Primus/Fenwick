using Fenwick.Api.Domain;
using Fenwick.Api.Rating;

namespace Fenwick.Api.Media;

/// <summary>The minimal facts the render gate decides on. Carries no session mode by design.</summary>
public sealed record RenderSubject(CharacterType Type, int? Age, bool ReferenceOnly, bool HasRatingRules)
{
    public static RenderSubject From(Character c)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new RenderSubject(c.CharacterType, c.Age, c.RatingRules?.ReferenceOnly ?? false, c.RatingRules is not null);
    }
}

/// <summary>The render gate's decision. A refusal is a hard stop; there is no "render anyway".</summary>
public sealed record RenderDecision(bool Allowed, string? Reason)
{
    public static readonly RenderDecision Allow = new(true, null);

    public static RenderDecision Refuse(string reason) => new(false, reason);
}

/// <summary>
/// The config-immune image-render gate (P3), the visual counterpart of the minor-safety input gate.
/// It answers one question — may this subject be rendered at all? — and takes no session rating,
/// commercial flag, or feature toggle, so there is no configuration surface through which a minor
/// could be rendered.
///
/// Locations (environments, not people) are renderable. A person is renderable only when positively
/// cleared as an adult: rating rules must have been derived, the character must not be reference-only,
/// and the age must be known and adult. The checks are independent on purpose (defense in depth) — a
/// minor is refused even if the derived rules were somehow stale or missing.
/// </summary>
public static class RenderPolicy
{
    public static RenderDecision Evaluate(RenderSubject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);

        if (subject.Type == CharacterType.Location)
        {
            return RenderDecision.Allow;
        }

        if (!subject.HasRatingRules)
        {
            return RenderDecision.Refuse("rating rules have not been derived");
        }

        if (subject.ReferenceOnly)
        {
            return RenderDecision.Refuse("character is reference-only and is never rendered");
        }

        if (subject.Age is null)
        {
            return RenderDecision.Refuse("character age is unknown");
        }

        if (subject.Age < RatingRuleDeriver.AdultAge)
        {
            return RenderDecision.Refuse("character is a minor");
        }

        return RenderDecision.Allow;
    }
}
