using robeem.Contracts.Common;
using robeem.Contracts.HR.Employees;
using robeem.Contracts.HR.Leaves;

namespace robeem.Web.ApiClients;

/// <summary>robeem.Api's requests for a leave, as an approver sees them (<c>api/leave-requests</c>).</summary>
public interface ILeaveRequestsApiClient
{
    /// <summary>Lists one page of the requests the user may decide, oldest first; a page past the end answers the last.</summary>
    Task<PagedResult<LeaveRequestItem>> ListPendingAsync(int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Lists one page of the user's team (a manager's direct reports, HR's everyone) with their leave balance for a working year, optionally of one employee.</summary>
    Task<PagedResult<LeaveBalanceItem>> ListTeamBalancesAsync(int year, string? search, int? employeeId, bool includeInactive, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Lists one page of the leaves of the user's team in a working year, newest first, optionally of one employee.</summary>
    Task<PagedResult<LeaveListItem>> ListTeamLeavesAsync(int? employeeId, int year, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Applies for a leave on an employee's behalf (<see cref="LeaveInput.EmployeeId"/>): approved at once, which adds the leave. A refusal comes back as the result's errors, keyed by <see cref="LeaveInput"/> property.</summary>
    Task<ApiSaveResult> ApplyOnBehalfAsync(LeaveInput input, CancellationToken cancellationToken);

    /// <summary>Finds the employees the user may apply for (a manager's direct reports; for HR, a search finds anyone), at most 20.</summary>
    Task<IReadOnlyList<EmployeeLookupItem>> FindApplicantsAsync(string? search, CancellationToken cancellationToken);

    /// <summary>Gets one employee the user may apply for, or null when there is none such or the user may not.</summary>
    Task<EmployeeLookupItem?> GetApplicantAsync(int employeeId, CancellationToken cancellationToken);

    /// <summary>Approves or rejects a request. A refusal comes back as the result's errors, keyed by <see cref="LeaveRequestDecision"/> property.</summary>
    Task<ApiSaveResult> DecideAsync(int id, LeaveRequestDecision decision, CancellationToken cancellationToken);
}
