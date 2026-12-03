using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Fenwick.Api.World.Presence;

namespace Fenwick.Api.World;

/// <summary>How a turn moved the world clock (SCRUM-13).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ClockAdvanceKind>))]
public enum ClockAdvanceKind
{
    /// <summary>Idle chatter: no time passes.</summary>
    Hold,

    /// <summary>An ordinary exchange: the clock creeps forward one tick.</summary>
    Tick,

    /// <summary>A time cue ("let's meet tonight", "the next morning") jumped the clock to a time-of-day.</summary>
    Jump
}

/// <summary>
/// The clock decision for one turn. <see cref="NewTick"/> is the session tick after the turn and
/// <see cref="DaysAdvanced"/> how many midnights a jump crossed (the world date moves by that much).
/// <see cref="Cue"/> is the phrase that caused a jump, for surfacing to the player.
/// </summary>
public sealed record ClockDecision(ClockAdvanceKind Kind, int NewTick, int DaysAdvanced, string? Cue);

/// <summary>
/// Content-aware world-clock advance (SCRUM-13), layered on SCRUM-12's fixed resolution. Deliberately a
/// deterministic phrase heuristic, not a model: the same input at the same tick always yields the same
/// decision, and there is no model output to fail-safe. Only the <em>player's</em> words move the clock.
/// <list type="bullet">
/// <item><b>Hold</b> — the input is nothing but pleasantries ("Morning, Jonah!", "Nice weather today.").</item>
/// <item><b>Jump</b> — a statement (not a question) names a time-of-day ahead: "tonight", "this afternoon",
/// "tomorrow morning", "after I sleep"… The clock moves to the start of that period, crossing into the next
/// day when the period has already passed today or the cue says so.</item>
/// <item><b>Tick</b> — everything else, exactly as before.</item>
/// </list>
/// The policy is pure; the caller applies the safety boundary on any date change (see
/// <see cref="CrossesAdulthood"/>).
/// </summary>
public static class WorldClockPolicy
{
    private sealed record Cue(Regex Pattern, TimeOfDay Target, bool NextDay);

    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

    private static Regex R(string pattern) => new($@"\b(?:{pattern})\b", Opts);

    // Ordered most-specific first: "tomorrow evening" must win over "tomorrow" and "evening".
    private static readonly Cue[] Cues =
    [
        new(R(@"tomorrow\s+(?:afternoon|after\s+lunch)|the\s+(?:next|following)\s+afternoon"), TimeOfDay.Afternoon, true),
        new(R(@"tomorrow\s+(?:evening|night)|tomorrow\s+after\s+(?:dinner|supper)|the\s+(?:next|following)\s+evening"), TimeOfDay.Evening, true),
        new(R(@"tomorrow(?:\s+morning)?|the\s+(?:next|following)\s+(?:morning|day)|next\s+morning|first\s+thing\s+in\s+the\s+morning"
              + @"|after\s+(?:i|we|you)\s+(?:sleep|wake\s+up|get\s+some\s+sleep)|after\s+a\s+(?:good\s+)?night'?s\s+sleep"
              + @"|sleep\s+on\s+it|overnight|at\s+(?:dawn|sunrise|daybreak|first\s+light)"), TimeOfDay.Morning, true),
        new(R(@"midnight|late\s+tonight|late\s+at\s+night|in\s+the\s+(?:middle\s+of\s+the\s+)?night"), TimeOfDay.Night, false),
        new(R(@"tonight|this\s+evening|later\s+this\s+evening|at\s+(?:dusk|sunset|nightfall)|after\s+(?:dinner|supper)"), TimeOfDay.Evening, false),
        new(R(@"this\s+afternoon|after\s+lunch|at\s+(?:noon|midday|lunchtime)"), TimeOfDay.Afternoon, false),
        new(R(@"in\s+the\s+morning"), TimeOfDay.Morning, false),
    ];

    // Pleasantries that make up idle chatter. Phrases are matched first, then single words.
    private static readonly Regex Pleasantry = new(
        @"\b(?:good\s+(?:morning|afternoon|evening|day|night)|how\s+are\s+(?:you|things)(?:\s+doing)?|how'?s\s+(?:it\s+going|things|your\s+day)"
        + @"|how\s+do\s+you\s+do|nice\s+to\s+(?:see|meet)\s+you|(?:nice|lovely|fine|beautiful|grand)\s+(?:weather|day|morning|evening)"
        + @"|thank\s+you|see\s+you|take\s+care|have\s+a\s+(?:nice|good|lovely)\s+(?:day|one))\b",
        Opts);

    private static readonly HashSet<string> SmallTalkWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "hi", "hello", "hey", "howdy", "hiya", "morning", "afternoon", "evening", "greetings", "thanks", "cheers",
        "ok", "okay", "sure", "yes", "yeah", "yep", "no", "nope", "mm", "mmm", "hmm", "ah", "oh", "ha", "haha", "lol",
        "nice", "great", "cool", "lovely", "right", "indeed", "alright", "bye", "goodbye", "well", "so",
        // filler that rides along with a pleasantry
        "you", "all", "everyone", "everybody", "both", "of", "there", "folks", "friend", "friends", "today", "again",
        "to", "dear", "and", "too", "doing", "is", "it", "a", "the"
    };

    /// <summary>Decides how the clock moves for a player's turn input at the given tick and resolution.</summary>
    public static ClockDecision Decide(string input, int tick, int ticksPerPeriod)
    {
        var resolution = Math.Max(1, ticksPerPeriod);
        var text = (input ?? string.Empty).Trim();

        // A question about a time ("are you free tonight?") is not the player moving time on.
        if (!text.EndsWith('?'))
        {
            foreach (var cue in Cues)
            {
                var match = cue.Pattern.Match(text);
                if (match.Success && JumpTo(tick, resolution, cue.Target, cue.NextDay) is { } jump)
                {
                    return jump with { Cue = match.Value };
                }
            }
        }

        if (IsIdleChatter(text))
        {
            return new ClockDecision(ClockAdvanceKind.Hold, tick, 0, null);
        }

        return new ClockDecision(ClockAdvanceKind.Tick, tick + 1, 0, null);
    }

    /// <summary>
    /// The first tick of the next <paramref name="target"/> period strictly ahead of now (tomorrow's when
    /// <paramref name="nextDay"/>). Null when the cue names the period it already is today — no jump.
    /// </summary>
    private static ClockDecision? JumpTo(int tick, int resolution, TimeOfDay target, bool nextDay)
    {
        var periodIndex = Math.Max(0, tick) / resolution;
        var day = periodIndex / 4;
        var current = (TimeOfDay)(periodIndex % 4);

        int targetDay;
        if (nextDay || target < current)
        {
            targetDay = day + 1;
        }
        else if (target > current)
        {
            targetDay = day;
        }
        else
        {
            return null; // "tonight" said in the evening: already there.
        }

        var newTick = (targetDay * 4 + (int)target) * resolution;
        return newTick > tick ? new ClockDecision(ClockAdvanceKind.Jump, newTick, targetDay - day, null) : null;
    }

    /// <summary>True when the input is only pleasantries and filler — small talk that should not pass time.</summary>
    public static bool IsIdleChatter(string input)
    {
        var text = (input ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return false;
        }

        var phrases = Pleasantry.Matches(text).Count;
        var rest = Pleasantry.Replace(text, " ");
        var words = Regex.Split(rest, @"[^A-Za-z']+").Where(w => w.Length > 0).ToList();
        if (words.Count + phrases > 10)
        {
            return false;
        }

        var unknown = words.Count(w => !SmallTalkWords.Contains(w));
        var hasPleasantry = phrases > 0 || words.Any(w => SmallTalkWords.Contains(w) && IsGreetingWord(w));

        // Allow one unknown word (usually a name: "Morning, Jonah!").
        return hasPleasantry && unknown <= 1;
    }

    private static bool IsGreetingWord(string w) => w.ToLowerInvariant() switch
    {
        "hi" or "hello" or "hey" or "howdy" or "hiya" or "morning" or "afternoon" or "evening" or "greetings"
            or "thanks" or "cheers" or "bye" or "goodbye" or "ok" or "okay" or "sure" or "yes" or "yeah" or "yep"
            or "no" or "nope" or "mm" or "mmm" or "hmm" or "ha" or "haha" or "lol" or "nice" or "great" or "cool"
            or "lovely" or "alright" or "indeed" => true,
        _ => false
    };

    /// <summary>
    /// The SCRUM-6 safety boundary for an in-place date move: true if any of the given birthdays is under 18
    /// at <paramref name="from"/> and 18+ at <paramref name="to"/>. The clock may never carry anyone across
    /// that line on its own — that is a deliberate calendar/clone gesture, not a side effect of chatting.
    /// </summary>
    public static bool CrossesAdulthood(IEnumerable<DateOnly?> birthdays, DateOnly from, DateOnly to) =>
        birthdays.Any(b =>
            WorldCalendar.AgeInYears(b, from) is { } before && before < Rating.RatingRuleDeriver.AdultAge
            && WorldCalendar.AgeInYears(b, to) is { } after && after >= Rating.RatingRuleDeriver.AdultAge);
}
