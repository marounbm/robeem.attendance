using robeem.Contracts.Attendance;
using robeem.Contracts.Common;

namespace robeem.Web.ApiClients;

/// <summary>robeem.Api's calculated attendance (<c>api/attendance/records</c>).</summary>
public interface IRecordsApiClient
{
    /// <param name="status">Calculated, PendingReview, Approved or Rejected; null for any.</param>
    /// <param name="page">The 1-based page of days.</param>
    /// <param name="pageSize">Days per page.</param>
    /// <param name="sort">The column the whole list is sorted by, before it is cut into pages.</param>
    /// <param name="descending">Whether the sort runs from the highest to the lowest.</param>
    /// <param name="underTime">true: only the days shown as Under timed; false: not those; null: all.</param>
    /// <param name="inferred">true: only the days whose calculation used an inferred punch type; false: not those; null: all.</param>
    /// <param name="overtime">true: only the days with overtime; false: not those; null: all.</param>
    /// <param name="minPunches">Only days with at least this many punches that count; null: no lower limit.</param>
    /// <param name="maxPunches">Only days with at most this many punches that count; null: no upper limit.</param>
    Task<PagedResult<RecordDayListItem>> ListAsync(DateTime? from, DateTime? to, int? employeeId, string? status, bool onlyWithExceptions, int page, int pageSize, RecordSortField sort, bool descending, bool? underTime, bool? inferred, bool? overtime, int? minPunches, int? maxPunches, CancellationToken cancellationToken);

    /// <summary>Lists the employees whose days the user may see, to filter the list by one of them.</summary>
    Task<IReadOnlyList<EmployeeOption>> ListEmployeeOptionsAsync(CancellationToken cancellationToken);

    /// <summary>One employee's day in full, or null when there is no such employee or the user may not see them.</summary>
    Task<RecordDayDetail?> GetDayAsync(int employeeId, DateTime date, CancellationToken cancellationToken);

    /// <summary>Runs the day through the processing engine again (HR only); null when there is no such employee.</summary>
    Task<ReprocessResponse?> ReprocessAsync(int employeeId, DateTime date, CancellationToken cancellationToken);

    /// <summary>Looks for missing days in a period (HR only), so that a no-show is raised for each scheduled day nobody punched on.</summary>
    Task<CheckMissingDaysResponse> CheckMissingDaysAsync(DateTime from, DateTime to, int? employeeId, CancellationToken cancellationToken);

    Task<ReprocessSinceResponse> ReprocessSinceAsync(DateTime from, int? employeeId, CancellationToken cancellationToken);
}
