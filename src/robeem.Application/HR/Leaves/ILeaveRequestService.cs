using robeem.Application.Common;
using robeem.Contracts.Common;
using robeem.Contracts.HR.Employees;
using robeem.Contracts.HR.Leaves;

namespace robeem.Application.HR.Leaves;

/// <summary>
/// An employee's requests for a leave. A request is held to the same rules as a leave HR saves; approving it adds that leave. A manager decides
/// the requests of their direct reports, HR everyone's, and nobody decides their own.
/// </summary>
public interface ILeaveRequestService
{
    /// <summary>Makes a request for the employee (whatever <see cref="LeaveInput.EmployeeId"/> says). Refused when the leave is not valid, overlaps a leave, or overlaps another request still pending.</summary>
    Task<SaveResult> RequestAsync(int employeeId, LeaveInput input, CancellationToken cancellationToken);

    /// <summary>
    /// A manager (for their direct reports) or HR (for anyone) applies for a leave on an employee's behalf. The applicant holds the approval step, so
    /// the request is approved at once and the leave added; the request stays on record with who entered it. It is held to the rules of a leave, and
    /// nothing is added when it is not valid. Nobody applies for themselves this way.
    /// </summary>
    Task<SaveResult> RequestOnBehalfAsync(LeaveApprover applicant, int employeeId, LeaveInput input, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the employees the applicant may apply for, by part of the number or name, ignoring case: at most 20, active ones only. A manager's are their
    /// direct reports (an empty search lists them); HR's are everyone's, found by a search (an empty one finds none).
    /// </summary>
    Task<IReadOnlyList<EmployeeLookupItem>> ListApplicantsAsync(LeaveApprover applicant, string? search, CancellationToken cancellationToken);

    /// <summary>One employee the applicant may apply for, or null when there is none such or the applicant may not.</summary>
    Task<EmployeeLookupItem?> GetApplicantAsync(LeaveApprover applicant, int employeeId, CancellationToken cancellationToken);

    /// <summary>Lists one page of the employee's own requests, newest first. A page past the end answers the last page; the page size is 1 to 200 (default 20).</summary>
    Task<PagedResult<LeaveRequestItem>> ListMineAsync(int employeeId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Lists one page of the pending requests the approver may decide, oldest first, so none waits behind newer ones.</summary>
    Task<PagedResult<LeaveRequestItem>> ListPendingAsync(LeaveApprover approver, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>
    /// Approves or rejects a pending request. Approving adds the leave, and is refused (the request stays pending) when the leave can no longer be
    /// added, for example because HR has since saved an overlapping one. Rejecting needs a note.
    /// </summary>
    Task<SaveResult> DecideAsync(int requestId, LeaveApprover approver, LeaveRequestDecision decision, CancellationToken cancellationToken);
}
