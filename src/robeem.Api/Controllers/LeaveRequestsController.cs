using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using robeem.Api.Security;
using robeem.Application.HR.Leaves;
using robeem.Application.Security;
using robeem.Contracts.Common;
using robeem.Contracts.HR.Employees;
using robeem.Contracts.HR.Leaves;

namespace robeem.Api.Controllers;

/// <summary>
/// The requests for a leave an approver decides: a Manager those of their direct reports, HR everyone's. Nobody decides their own. They can also apply
/// for an employee on their behalf. An employee asks and reads their own requests on <c>api/me/leave-requests</c>.
/// </summary>
[ApiController]
[Authorize(Roles = AttendanceRoles.Approvers)]
[Route("api/leave-requests")]
public sealed class LeaveRequestsController : ControllerBase
{
    private readonly ILeaveRequestService _requests;
    private readonly ILeaveBalanceService _balances;
    private readonly ILeaveService _leaves;
    private readonly ICurrentUser _user;

    public LeaveRequestsController(ILeaveRequestService requests, ILeaveBalanceService balances, ILeaveService leaves, ICurrentUser user)
    {
        _requests = requests;
        _balances = balances;
        _leaves = leaves;
        _user = user;
    }

    /// <summary>
    /// The balance of the user's team for a working year (January to December): the days allowed, the annual leave taken and what is left. A manager's
    /// team is their direct reports, HR's everyone.
    /// </summary>
    /// <param name="year">The working year (default: the current one).</param>
    /// <param name="search">Part of the employee's number or name.</param>
    /// <param name="employeeId">Only this employee (nobody when the user may not see them).</param>
    /// <param name="includeInactive">Also the employees who are no longer active.</param>
    /// <param name="page">The 1-based page (default 1). A page past the end answers the last page.</param>
    /// <param name="pageSize">Employees per page (default 20, at most 200).</param>
    [HttpGet("team-balances")]
    public async Task<ActionResult<PagedResult<LeaveBalanceItem>>> TeamBalances(int? year, string? search, int? employeeId, bool includeInactive, int page, int pageSize, CancellationToken cancellationToken)
    {
        if (Approver() is not { } approver)
        {
            return NotLinked();
        }

        var filter = new LeaveBalanceFilter(year is > 0 and < 10000 ? year.Value : DateTime.Today.Year, search, includeInactive, page <= 0 ? 1 : page, pageSize, TeamOf(approver), employeeId);
        return await _balances.ListAsync(filter, cancellationToken);
    }

    /// <summary>The leaves of the user's team (a manager's direct reports, HR's everyone), newest first, in a working year.</summary>
    /// <param name="employeeId">Only this employee's leaves (none when the user may not see them).</param>
    /// <param name="year">The working year (default: the current one).</param>
    /// <param name="page">The 1-based page (default 1). A page past the end answers the last page.</param>
    /// <param name="pageSize">Leaves per page (default 20, at most 200).</param>
    [HttpGet("team-leaves")]
    public async Task<ActionResult<PagedResult<LeaveListItem>>> TeamLeaves(int? employeeId, int? year, int page, int pageSize, CancellationToken cancellationToken)
    {
        if (Approver() is not { } approver)
        {
            return NotLinked();
        }

        var shown = year is > 0 and < 10000 ? year.Value : DateTime.Today.Year;
        var filter = new LeaveFilter(employeeId, null, new DateTime(shown, 1, 1), new DateTime(shown, 12, 31), null, page <= 0 ? 1 : page, pageSize, TeamOf(approver));
        return await _leaves.ListAsync(filter, cancellationToken);
    }

    /// <summary>The requests waiting for the user to decide, oldest first.</summary>
    /// <param name="page">The 1-based page (default 1). A page past the end answers the last page.</param>
    /// <param name="pageSize">Requests per page (default 20, at most 200).</param>
    [HttpGet("pending")]
    public async Task<ActionResult<PagedResult<LeaveRequestItem>>> Pending(int page, int pageSize, CancellationToken cancellationToken)
    {
        if (Approver() is not { } approver)
        {
            return NotLinked();
        }

        return await _requests.ListPendingAsync(approver, page <= 0 ? 1 : page, pageSize, cancellationToken);
    }

    /// <summary>
    /// Applies for a leave on an employee's behalf (<c>employeeId</c> in the body): a manager for their direct reports, HR for anyone. The user holds the
    /// approval step, so the request is approved at once and the leave added; it stays on record with who entered it.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<CreatedResponse>> ApplyOnBehalf(LeaveInput input, CancellationToken cancellationToken)
    {
        if (Approver() is not { } applicant)
        {
            return NotLinked();
        }

        var result = await _requests.RequestOnBehalfAsync(applicant, input.EmployeeId, input, cancellationToken);
        if (result.Succeeded)
        {
            return StatusCode(StatusCodes.Status201Created, new CreatedResponse { Id = result.Id!.Value });
        }

        foreach (var (field, message) in result.Errors)
        {
            ModelState.AddModelError(field, message);
        }

        return ValidationProblem(ModelState);
    }

    /// <summary>
    /// The employees the user may apply for, found by part of the number or name: at most 20. A manager's are their direct reports (no search lists them);
    /// HR's are everyone's, found by a search.
    /// </summary>
    [HttpGet("employees")]
    public async Task<ActionResult<IReadOnlyList<EmployeeLookupItem>>> Applicants(string? search, CancellationToken cancellationToken)
    {
        if (Approver() is not { } applicant)
        {
            return NotLinked();
        }

        return Ok(await _requests.ListApplicantsAsync(applicant, search, cancellationToken));
    }

    /// <summary>One employee the user may apply for; 404 when there is none such, or the user may not.</summary>
    [HttpGet("employees/{id:int}")]
    public async Task<ActionResult<EmployeeLookupItem>> Applicant(int id, CancellationToken cancellationToken)
    {
        if (Approver() is not { } applicant)
        {
            return NotLinked();
        }

        return await _requests.GetApplicantAsync(applicant, id, cancellationToken) is { } found ? found : NotFound();
    }

    /// <summary>Approves (which adds the leave) or rejects (with a note) a request.</summary>
    [HttpPost("{id:int}/decision")]
    public async Task<IActionResult> Decide(int id, LeaveRequestDecision decision, CancellationToken cancellationToken)
    {
        if (Approver() is not { } approver)
        {
            return NotLinked();
        }

        var result = await _requests.DecideAsync(id, approver, decision, cancellationToken);
        if (result.NotFound)
        {
            return NotFound();
        }

        if (result.Succeeded)
        {
            return NoContent();
        }

        foreach (var (field, message) in result.Errors)
        {
            ModelState.AddModelError(field, message);
        }

        return ValidationProblem(ModelState);
    }

    /// <summary>The manager whose direct reports the user may see: nobody is left out for HR (null), else the user themselves.</summary>
    private static int? TeamOf(LeaveApprover approver) => approver.IsHr ? null : approver.EmployeeId;

    /// <summary>The user as an approver, or null with nobody to decide as: a manager needs an employee of their own; HR does not.</summary>
    private LeaveApprover? Approver()
    {
        var isHr = _user.IsInRole(AttendanceRoles.HRAdministrator);
        var isManager = _user.IsInRole(AttendanceRoles.Manager);
        if (_user.EmployeeId is { } employeeId)
        {
            return new LeaveApprover(employeeId, isManager, isHr);
        }

        return isHr ? new LeaveApprover(0, false, true) : null;
    }

    private ObjectResult NotLinked() =>
        Problem(statusCode: StatusCodes.Status403Forbidden, title: "Your account is not linked to an employee (no employee_id claim). Only HR can decide leave requests without one.");
}
