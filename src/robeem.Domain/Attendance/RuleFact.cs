namespace robeem.DataModel;

/// <summary>
/// A fact a rule's condition can look at. The list is fixed: every fact is something the calculation already knows, so a rule can
/// be shown as a sentence and checked before it is published.
/// </summary>
public enum RuleFact
{
    /// <summary>How long the gap between a check-out and the next check-in lasted, in minutes. Interpretation only.</summary>
    GapMinutes,

    /// <summary>How far the gap's start is from the scheduled break start, in minutes, either way. Interpretation only.</summary>
    GapStartOffsetMinutes,

    /// <summary>How much of the gap approved part-day leave covers, in percent. Interpretation only.</summary>
    GapExcusedPercent,

    /// <summary>
    /// How far the finding goes past what is allowed, in minutes: the break beyond the scheduled break (a long break), or how early or
    /// late the break started. Exception only.
    /// </summary>
    MinutesOver,

    /// <summary>Whether the shift has a scheduled break (1 or 0).</summary>
    ShiftHasBreak,

    /// <summary>Whether the shift ends after midnight (1 or 0).</summary>
    ShiftIsOvernight,

    /// <summary>The minutes of the shift covered by part-day approved leave. Exception only.</summary>
    ExcusedMinutes,

    /// <summary>How long ago the shift ended, in minutes. Only a rule about a no-show or a missing check-out can use it: it is how long to wait before a shift is one of those.</summary>
    MinutesAfterShiftEnd,

    /// <summary>How long a break lasted, in whole minutes (a gap between a check-out and a check-in, or a break-out and its break-in). Only a rule that counts a short break as work can use it.</summary>
    BreakMinutes,

    /// <summary>How far the punch a rule looks at is from the shift's start (morning rules) or end (evening rules), in minutes, either way. Only the rules that fix punches can use it.</summary>
    PunchOffsetMinutes,

    /// <summary>How many minutes apart the two punches a rule looks at are. Only a rule that keeps the first of two close punches can use it.</summary>
    PunchGapMinutes,
}
