using System.Globalization;
using robeem.Contracts.Attendance;

namespace robeem.Web.Models;

public sealed class DayCorrectionViewModel
{
    /// <summary>Gets the types a punch can have or be given.</summary>
    public static IReadOnlyList<string> EventTypes { get; } = ["CheckIn", "BreakOut", "BreakIn", "CheckOut"];

    public required DayCorrectionView Day { get; init; }

    public required DayCorrectionForm Form { get; init; }

    /// <summary>
    /// Gets the Attendance list the day was opened from, when it was, so that the day's page can offer the next day of that list again once the
    /// day has been corrected. Null when the page was opened some other way.
    /// </summary>
    public RecordListContext? List { get; init; }

    /// <summary>
    /// Gets the route values of the Attendance list narrowed to the days with an open exception, where the Exceptions page used to be: of the
    /// employee, when there is one, and in the month of the date, when there is one.
    /// </summary>
    public static Dictionary<string, string?> DaysWithExceptionsValues(int? employeeId, DateTime? date)
    {
        var values = new Dictionary<string, string?> { ["onlyWithExceptions"] = "true" };
        if (employeeId is { } id)
        {
            values["employeeId"] = id.ToString(CultureInfo.InvariantCulture);
        }

        if (date is { } day)
        {
            AddMonth(values, day);
        }

        return values;
    }

    /// <summary>Gets the route values of the employee's My attendance page for the month of <paramref name="date"/>, where a correction of their own day returns to.</summary>
    public static Dictionary<string, string?> MyAttendanceValues(DateTime date)
    {
        var values = new Dictionary<string, string?>();
        AddMonth(values, date);
        return values;
    }

    /// <summary>Gets the route values of My attendance for the day being corrected.</summary>
    public Dictionary<string, string?> ToMyAttendanceValues() => MyAttendanceValues(Day.Date);

    /// <summary>Gets the route values of the Attendance list for the day being corrected: its days with an open exception, of its employee, in its month.</summary>
    public Dictionary<string, string?> ToDaysWithExceptionsValues() => DaysWithExceptionsValues(Day.EmployeeId, Day.Date);

    /// <summary>Gets the route values of the day's page: the day, and the list it came from when there is one.</summary>
    public Dictionary<string, string?> BackToDayValues()
    {
        var values = List is { Position: > 0 } ? List.ToDayValues(List.Position) : new Dictionary<string, string?>();
        values["employeeId"] = Day.EmployeeId.ToString(CultureInfo.InvariantCulture);
        values["date"] = Day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return values;
    }

    private static void AddMonth(Dictionary<string, string?> values, DateTime day)
    {
        var first = new DateTime(day.Year, day.Month, 1);
        values["from"] = first.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        values["to"] = first.AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
