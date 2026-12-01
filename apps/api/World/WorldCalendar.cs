namespace Fenwick.Api.World;

/// <summary>
/// The world's calendar. A character's age is a <em>derived</em> function of its birthday and the
/// session's world date (SCRUM-6) — it is never stored. Seed ages are anchored at <see cref="Epoch"/>
/// so that, for a session sitting at the default world date, a character's derived age equals the age
/// it was authored with, and the whole world is deterministic.
///
/// Derived age is a trusted <em>world-logic</em> input (presence, relationships, scene context) and is
/// only ever allowed to make the minor-safety gate <em>more</em> restrictive (de-aging an adult into a
/// child locks them). It can never clear the intrinsic "originates as a minor" marker, so the calendar
/// can never promote a canonical minor to a renderable/voiceable/interactable adult.
/// </summary>
public static class WorldCalendar
{
    /// <summary>The world's reference "present day". A new session's world date defaults to this.</summary>
    public static readonly DateOnly Epoch = new(2026, 12, 1);

    /// <summary>
    /// Whole years from <paramref name="birthday"/> to <paramref name="asOf"/>, or null when the
    /// birthday is unknown (which the gate treats as the fail-safe "unknown age → locked" case).
    /// A world date before the birthday clamps to 0 rather than going negative; existence gating
    /// (a character absent before they are born) is a separate, later concern.
    /// </summary>
    public static int? AgeInYears(DateOnly? birthday, DateOnly asOf)
    {
        if (birthday is not { } b)
        {
            return null;
        }

        var age = asOf.Year - b.Year;
        if (asOf < b.AddYears(age))
        {
            age--;
        }

        return age < 0 ? 0 : age;
    }

    /// <summary>The birthday that yields <paramref name="age"/> whole years at <see cref="Epoch"/>.
    /// Used to turn an authored age (seeds) into the stored birthday.</summary>
    public static DateOnly BirthdayForAge(int age) => Epoch.AddYears(-age);
}
