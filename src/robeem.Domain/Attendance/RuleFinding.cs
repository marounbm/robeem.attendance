namespace robeem.DataModel;

/// <summary>What an exception rule is about. Stored as its name.</summary>
public enum RuleFinding
{
    /// <summary>The breaks lasted longer than the scheduled break allows.</summary>
    LongBreak,

    /// <summary>The break started later than scheduled.</summary>
    LateBreak,

    /// <summary>The break started earlier than scheduled.</summary>
    EarlyBreak,

    /// <summary>A shift with a scheduled break was worked with no break punches: the break punches are reported missing.</summary>
    NoBreak,

    /// <summary>A scheduled shift passed without a single punch.</summary>
    NoShow,

    /// <summary>
    /// A shift is over and the employee is still checked in (or a break is still open). The rules say how long to wait after the shift ends before it
    /// is raised, but never whether: it is always raised 24 hours after the shift ended, so a day can always be corrected.
    /// </summary>
    MissingCheckOut,

    /// <summary>
    /// A complete shift, once it is over, in which less was worked than scheduled (late, left early, a longer break, or any mix). The fact
    /// <see cref="RuleFact.MinutesOver"/> is how many minutes short the day is, after the time on approved leave.
    /// </summary>
    ShortHours,

    /// <summary>
    /// The check-in came after the shift started, beyond the policy's grace and any approved leave at the start. The fact
    /// <see cref="RuleFact.MinutesOver"/> is how many minutes late, so a rule can allow some more.
    /// </summary>
    LateCheckIn,

    /// <summary>
    /// The check-out came before the shift ended, beyond the policy's grace and any approved leave at the end. The fact
    /// <see cref="RuleFact.MinutesOver"/> is how many minutes early.
    /// </summary>
    EarlyCheckOut,

    /// <summary>
    /// A complete shift worked for longer than scheduled, by at least the policy's overtime threshold. The fact <see cref="RuleFact.MinutesOver"/>
    /// is how many minutes of overtime, so a rule can allow some more. It is in addition to the policy's pre-approval of overtime, which is unchanged.
    /// </summary>
    Overtime,

    /// <summary>
    /// Punches on a day, or at a time, when no shift is scheduled for an employee who is not paid by the hour (a day off, a holiday, or no schedule at
    /// all). It is in addition to the review the record waits for, which is unchanged.
    /// </summary>
    UnscheduledWork,
}
