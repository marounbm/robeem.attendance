using robeem.DataModel;

namespace robeem.Application.Attendance;

/// <summary>
/// Which sequence a date is in: one cycle of an employee's time schedule (a week for the Standard Week, longer for a rotating roster). It lets a list
/// of days show where one sequence ends and the next begins. Pure.
/// </summary>
public static class ScheduleSequences
{
    private const int WeekDays = 7;

    /// <summary>
    /// The number of the sequence <paramref name="date"/> is in. Dates of one sequence share it and the next sequence's number is one more.
    /// With no <paramref name="schedule"/> the sequence is the calendar week, Monday to Sunday.
    /// </summary>
    public static int NumberOf(TimeSchedule? schedule, DateTime date)
    {
        var day = date.Date;
        var period = schedule is { CyclePeriod: > 0 } ? schedule.CyclePeriod : WeekDays;

        // The first day of the sequence: cycle day 1 (Monday when there is no schedule). Every first day is a whole number of periods from the last,
        // so dividing by the period counts the sequences one by one.
        var start = schedule is { CyclePeriod: > 0 }
            ? day.AddDays(-(schedule.GetCycleDay(day) - 1))
            : day.AddDays(-(((int)day.DayOfWeek + 6) % WeekDays));
        return DateOnly.FromDateTime(start).DayNumber / period;
    }
}
