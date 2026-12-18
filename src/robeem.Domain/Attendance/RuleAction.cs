namespace robeem.DataModel;

/// <summary>What a rule does when its conditions hold. Stored as its name.</summary>
public enum RuleAction
{
    /// <summary>Read the gap as the break: its two punches are retyped and marked inferred. A punch is never invented.</summary>
    InferBreak,

    /// <summary>Raise an exception for the finding.</summary>
    RaiseException,

    /// <summary>Do not raise an exception for the finding. Needs a reason, and is audited when the rule set is published.</summary>
    SuppressException,

    /// <summary>Count a short break (a break-out followed at once by its break-in) as work: both punches are left out of the calculation. A stored punch is never changed.</summary>
    IgnoreShortBreak,

    /// <summary>
    /// A day with a check-out near the start of the shift and no check-in at all: the check-out is read as the check-in (retyped and marked
    /// inferred). The punch exists; none is invented.
    /// </summary>
    LoneCheckOutIsCheckIn,

    /// <summary>A day with a check-in near the end of the shift and no check-out at all: the check-in is read as the check-out (retyped and marked inferred).</summary>
    LoneCheckInIsCheckOut,

    /// <summary>
    /// The first two punches of the day are a check-in followed by another check-in or a check-out, close together and near the start of the shift: the
    /// first is the check-in and the second is left out of the calculation. A stored punch is never changed.
    /// </summary>
    KeepFirstMorningPunch,

    /// <summary>
    /// The last two punches of the day are both check-outs, close together and near the end of the shift: the first is the check-out and the second is left
    /// out of the calculation. A check-in followed by a check-out is <see cref="KeepFirstEveningCheckInPunch"/>.
    /// </summary>
    KeepFirstEveningPunch,

    /// <summary>
    /// A break-in where the break-out belongs (no break is open, and the punch is near the scheduled start of the break): the break-in is read as the
    /// break-out (retyped and marked inferred). It covers a break-in said twice and a break-in instead of a break-out. The punch exists; none is invented.
    /// </summary>
    BreakInIsBreakOut,

    /// <summary>
    /// A break-out where the break-in belongs (a break is already open, and the punch is near the scheduled end of the break): the break-out is read as the
    /// break-in (retyped and marked inferred). It covers a break-out said twice and a break-out instead of a break-in.
    /// </summary>
    BreakOutIsBreakIn,

    /// <summary>
    /// The last two punches of the day are both check-outs, close together, and the second is near the end of the shift: the second is the check-out and
    /// the first is left out of the calculation (the person punched out, then again, and the later one is the one that counts). A stored punch is never
    /// changed. The mirror of <see cref="KeepFirstEveningPunch"/>, which measures from the first; when both are on, that one reads the pair first.
    /// </summary>
    KeepLastEveningPunch,

    /// <summary>
    /// The last two punches of the day are a check-in (after a check-in, with no check-out between) and then a check-out, close together and near the end
    /// of the shift: the check-in is read as the check-out (retyped and marked inferred) and the check-out is left out of the calculation. It is the second
    /// half of what <see cref="KeepFirstEveningPunch"/> used to do, which now reads two check-outs only.
    /// </summary>
    KeepFirstEveningCheckInPunch,

    /// <summary>
    /// The first two punches of the day are both check-ins, close together, and the second is near the start of the shift: the second is the check-in and the
    /// first is left out of the calculation. The mirror of <see cref="KeepFirstMorningPunch"/>, which keeps the first; when both are on, that one reads the pair first.
    /// </summary>
    KeepLastMorningPunch,

    /// <summary>
    /// The last two punches of the day are a check-in (after a check-in, with no check-out between) and then a check-out, close together, and the check-out is
    /// near the end of the shift: the check-in is left out of the calculation and the check-out counts as it is. Nothing is retyped or inferred, because the
    /// kept punch is one the machine labelled a check-out. The other way to read this pair is <see cref="KeepFirstEveningCheckInPunch"/>; when both are on,
    /// that one reads the pair first.
    /// </summary>
    KeepEveningCheckOutPunch,

    /// <summary>
    /// The first two punches of the day are a check-out and then a check-in, close together, and the check-in is near the start of the shift: the check-out is
    /// left out of the calculation and the check-in counts as it is (a check-out with no check-in before it is a slip). Nothing is retyped or inferred.
    /// </summary>
    KeepMorningCheckInPunch,

    /// <summary>
    /// Two check-ins one after the other, no more than so many minutes apart, anywhere in the day (no shift needed): the first counts and the later one is
    /// left out of the calculation. The edge rules read a pair at the start or end of the shift first. Repeats are read until none is left, so three taps
    /// become one.
    /// </summary>
    KeepFirstRepeatedCheckIn,

    /// <summary>Two check-ins one after the other, close together, anywhere in the day: the later one counts and the earlier one is left out.</summary>
    KeepLastRepeatedCheckIn,

    /// <summary>Two check-outs one after the other, close together, anywhere in the day: the first counts and the later one is left out.</summary>
    KeepFirstRepeatedCheckOut,

    /// <summary>Two check-outs one after the other, close together, anywhere in the day: the later one counts, which is the time the person left, and the earlier one is left out.</summary>
    KeepLastRepeatedCheckOut,

    /// <summary>Two break-outs, or two break-ins, one after the other and close together, anywhere in the day: the first counts and the later one is left out.</summary>
    KeepFirstRepeatedBreakPunch,
}
