using Fenwick.Api.Domain;
using Fenwick.Api.Rating;
using Fenwick.Api.World;

namespace Fenwick.Api.Media;

/// <summary>
/// The minimal facts the render gate decides on. It carries no session <em>mode</em> (rating,
/// commercial flag, feature toggle) by design. <see cref="DerivedAge"/> is the one session-dependent
/// input — the character's age at the session's world date — and it is admitted only because it can
/// solely <em>add</em> a refusal (a de-aged adult), never clear the intrinsic minor lock. When no world
/// date is in context it is null and only the intrinsic, calendar-immune checks apply.
/// </summary>
public sealed record RenderSubject(
    CharacterType Type,
    bool OriginatesAsMinor,
    bool BirthdayKnown,
    bool ReferenceOnly,
    bool HasRatingRules,
    int? DerivedAge)
{
    /// <summary>Intrinsic-only subject (no world date in context): the calendar-immune backstop.</summary>
    public static RenderSubject From(Character c)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new RenderSubject(
            c.CharacterType,
            c.OriginatesAsMinor,
            c.Birthday is not null,
            c.RatingRules?.ReferenceOnly ?? false,
            c.RatingRules is not null,
            DerivedAge: null);
    }

    /// <summary>Subject evaluated at a session's world date, so a de-aged adult is also refused.</summary>
    public static RenderSubject From(Character c, DateOnly worldDate)
    {
        ArgumentNullException.ThrowIfNull(c);
        return From(c) with { DerivedAge = WorldCalendar.AgeInYears(c.Birthday, worldDate) };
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
/// its birthday must be known, and it must not originate as a minor. The checks are independent on
/// purpose (defense in depth) — a minor is refused even if the derived rules were somehow stale or
/// missing. SCRUM-6: the clearance is on the intrinsic, calendar-immune marker, never on a computed
/// age, so advancing the world clock can never render a canonical minor. The one calendar-aware check,
/// <see cref="RenderSubject.DerivedAge"/>, is strictly additive: de-aging an adult into childhood is
/// also refused, but no world date can ever lift the intrinsic lock.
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

        if (!subject.BirthdayKnown)
        {
            return RenderDecision.Refuse("character age is unknown");
        }

        if (subject.OriginatesAsMinor)
        {
            return RenderDecision.Refuse("character originates as a minor");
        }

        if (subject.DerivedAge is { } age && age < RatingRuleDeriver.AdultAge)
        {
            return RenderDecision.Refuse("character is a minor at the current world date");
        }

        return RenderDecision.Allow;
    }
}
