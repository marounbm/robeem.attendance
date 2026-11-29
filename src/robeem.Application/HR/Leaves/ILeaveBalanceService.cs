using robeem.Contracts.Common;
using robeem.Contracts.HR.Leaves;

namespace robeem.Application.HR.Leaves;

public interface ILeaveBalanceService
{
    /// <summary>
    /// Lists one page of employees with their leave balance for a working year, by first name then last name then id (the name as it is shown). The total is counted with
    /// the same filters; a page past the end answers the last page; the page size is 1 to 200 (default 20).
    /// </summary>
    Task<PagedResult<LeaveBalanceItem>> ListAsync(LeaveBalanceFilter filter, CancellationToken cancellationToken);

    /// <summary>One employee's balance for a working year, or null when there is no such employee.</summary>
    Task<LeaveBalanceItem?> GetAsync(int employeeId, int year, CancellationToken cancellationToken);
}
