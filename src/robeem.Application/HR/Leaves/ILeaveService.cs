using robeem.Application.Common;
using robeem.Contracts.Common;
using robeem.Contracts.HR.Leaves;
using robeem.DataModel;

namespace robeem.Application.HR.Leaves;

public interface ILeaveService
{
    /// <summary>
    /// Lists one page of leaves, newest first (by first day, then id), with the number that match on every page together. The page size
    /// is 1 to 200 (default 20); a page past the end answers the last page.
    /// </summary>
    Task<PagedResult<LeaveListItem>> ListAsync(LeaveFilter filter, CancellationToken cancellationToken);

    Task<LeaveListItem?> GetAsync(int id, CancellationToken cancellationToken);

    /// <summary>
    /// Checks a leave the way saving it would, saving nothing: the errors keyed by <see cref="LeaveInput"/> property (none when it is fine), and the
    /// leave as it would be saved, its times normalized. It is how a request for a leave is held to the same rules as a leave.
    /// </summary>
    Task<(IReadOnlyDictionary<string, string> Errors, EmployeeLeave Leave)> PrepareAsync(LeaveInput input, CancellationToken cancellationToken);

    Task<SaveResult> CreateAsync(LeaveInput input, CancellationToken cancellationToken);

    Task<SaveResult> UpdateAsync(int id, LeaveInput input, CancellationToken cancellationToken);

    Task<SaveResult> DeleteAsync(int id, CancellationToken cancellationToken);
}
