using robeem.Contracts.Attendance;
using robeem.DataModel;

namespace robeem.Application.Attendance;

/// <summary>
/// What the attendance days list is narrowed to, which page of it is asked for (1-based), and the column it is sorted by.
/// Without a sort it runs from the oldest day to the newest. <c>UnderTime</c> true keeps only the days shown as <i>Under timed</i> (approved, with time
/// worked short of the schedule); false leaves those out; null does not look at it. <c>Inferred</c> true keeps only the days whose current calculation used
/// a punch type that was inferred (by the policy or a rule) rather than given; false leaves those out. <c>Overtime</c> true keeps only the days with overtime; false leaves those out.
/// <c>MinPunches</c> and <c>MaxPunches</c> keep only the days whose number of punches that count (the Punches column) is at least, and at most, that number; null does not look at it.
/// </summary>
public sealed record RecordFilter(
    DateTime? From,
    DateTime? To,
    int? EmployeeId,
    AttendanceRecordStatus? Status,
    bool OnlyWithExceptions,
    int Page,
    int PageSize,
    RecordSortField Sort = RecordSortField.Date,
    bool Descending = false,
    bool? UnderTime = null,
    bool? Inferred = null,
    bool? Overtime = null,
    int? MinPunches = null,
    int? MaxPunches = null);
