using robeem.Contracts.HR.Leaves;
using robeem.DataModel;

namespace robeem.Application.HR.Leaves;

/// <summary>
/// How many days of a leave fall in a working year (the calendar year, January to December). Pure: the service gives it each employee's working days.
/// A whole-day leave counts each of its days in the year that is a working day for the employee. A part-day leave counts its hours as a fraction of
/// a working day of <see cref="LeaveBalanceItem.HoursPerDay"/> hours (at most one day), on its day when that is a working day in the year.
/// </summary>
public static class LeaveBalanceCalculator
{
    /// <summary>The days of the leave that fall in <paramref name="year"/>, counting only the days <paramref name="isWorkingDay"/> accepts.</summary>
    public static decimal DaysIn(EmployeeLeave leave, int year, Func<DateTime, bool> isWorkingDay)
    {
        var first = new DateTime(year, 1, 1);
        var last = new DateTime(year, 12, 31);
        var start = leave.StartDate.Date;
        var end = leave.EndDate.Date;

        if (leave.IsPartDay)
        {
            if (start < first || start > last || !isWorkingDay(start))
            {
                return 0m;
            }

            var hours = Set.TimeSpan(leave.StartTime, leave.EndTime);
            return Math.Round((decimal)Math.Min(1d, hours / LeaveBalanceItem.HoursPerDay), 2);
        }

        var days = 0;
        for (var day = start < first ? first : start; day <= end && day <= last; day = day.AddDays(1))
        {
            if (isWorkingDay(day))
            {
                days++;
            }
        }

        return days;
    }
}
