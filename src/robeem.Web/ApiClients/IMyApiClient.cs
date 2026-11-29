using robeem.Contracts.Common;
using robeem.Contracts.HR.Holidays;
using robeem.Contracts.HR.Leaves;

namespace robeem.Web.ApiClients;

/// <summary>What the Api shows an employee of their own record: <c>api/me</c>.</summary>
public interface IMyApiClient
{
    /// <summary>Lists one page of the signed-in employee's own leaves, newest first.</summary>
    Task<PagedResult<LeaveListItem>> ListLeavesAsync(DateTime? from, DateTime? to, string? type, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>The signed-in employee's own leave balance for a working year (January to December).</summary>
    Task<LeaveBalanceItem> GetLeaveBalanceAsync(int year, CancellationToken cancellationToken);

    /// <summary>Asks for a leave for the signed-in employee. It waits for their manager, or HR; a refusal comes back as the result's errors, keyed by <see cref="LeaveInput"/> property.</summary>
    Task<ApiSaveResult> RequestLeaveAsync(LeaveInput input, CancellationToken cancellationToken);

    /// <summary>Lists one page of the signed-in employee's own leave requests, newest first.</summary>
    Task<PagedResult<LeaveRequestItem>> ListLeaveRequestsAsync(int page, int pageSize, CancellationToken cancellationToken);

    Task<IReadOnlyList<HolidayItem>> ListHolidaysAsync(int year, CancellationToken cancellationToken);

    Task<IReadOnlyList<int>> ListHolidayYearsAsync(CancellationToken cancellationToken);
}
