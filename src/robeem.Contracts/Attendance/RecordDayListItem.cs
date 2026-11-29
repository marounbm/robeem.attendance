namespace robeem.Contracts.Attendance;

/// <summary>One employee's day as the records list shows it: the rollup of that date's current records.</summary>
public sealed class RecordDayListItem
{
    public int EmployeeId { get; init; }

    /// <summary>Gets a value indicating whether the day is the viewer's own: only the employee can correct it.</summary>
    public bool IsViewersOwnDay { get; init; }

    public string EmployeeNumber { get; init; } = string.Empty;

    public string EmployeeName { get; init; } = string.Empty;

    public DateTime AttendanceDate { get; init; }

    /// <summary>
    /// Gets the number of the sequence the day is in: the cycle of the employee's time schedule (a week for the Standard Week, longer for a rotation), or the
    /// calendar week, Monday to Sunday, for an employee with no schedule to read. Days of one sequence share a number and the next sequence's is one more, so a
    /// screen alternates its colors by whether the number is even. It is set when the page is read.
    /// </summary>
    public int SequenceNumber { get; set; }

    public TimeSpan TotalWorkingHours { get; init; }

    public TimeSpan TotalOvertimeHours { get; init; }

    public TimeSpan TotalBreakHours { get; init; }

    /// <summary>Gets the time of the day's scheduled shifts that approved leave or a public holiday covers.</summary>
    public TimeSpan TotalTimeOffHours { get; init; }

    /// <summary>Gets how much less than scheduled was worked, after approved leave.</summary>
    public TimeSpan TotalUndertimeHours { get; init; }

    /// <summary>Gets the number of current records that day, unscheduled work included.</summary>
    public int ShiftCount { get; init; }

    /// <summary>Gets the number of punches that day that count in the calculation (duplicates, replaced punches and those of unrecognized devices are left out).</summary>
    public int PunchCount { get; init; }

    /// <summary>Gets the number of exceptions that day that are not closed yet.</summary>
    public int ExceptionCount { get; init; }

    /// <summary>Gets a value indicating whether a correction the employee sent for this day is waiting for an approver's decision.</summary>
    public bool HasPendingApproval { get; init; }

    /// <summary>Gets a value indicating whether a punch type the day was calculated with was inferred (by the policy or a rule) rather than given by the machine or a person.</summary>
    public bool HasInferredPunches { get; init; }

    /// <summary>Gets the day's status: Calculated (shown as Approved), PendingReview, Approved or Rejected.</summary>
    public string Status { get; init; } = string.Empty;
}
