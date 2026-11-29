using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using robeem.Api.Security;
using robeem.Application.HR.Holidays;
using robeem.Application.HR.Leaves;
using robeem.Application.Security;
using robeem.Contracts.Common;
using robeem.Contracts.HR.Holidays;
using robeem.Contracts.HR.Leaves;

namespace robeem.Api.Controllers;

/// <summary>
/// What an employee sees of their own record, read only: their leaves and the company's holidays. The employee is always the signed-in user's own
/// (the <c>employee_id</c> claim), never a parameter, so nobody can ask for another's leaves here. Their days are read from
/// <c>api/attendance/records</c>, which already shows an employee only their own.
/// </summary>
[ApiController]
[Authorize(Roles = AttendanceRoles.Employee)]
[Route("api/me")]
public sealed class SelfServiceController : ControllerBase
{
    private readonly ILeaveService _leaves;
    private readonly ILeaveBalanceService _balances;
    private readonly ILeaveRequestService _requests;
    private readonly IHolidayService _holidays;
    private readonly ICurrentUser _user;

    public SelfServiceController(ILeaveService leaves, ILeaveBalanceService balances, ILeaveRequestService requests, IHolidayService holidays, ICurrentUser user)
    {
        _leaves = leaves;
        _balances = balances;
        _requests = requests;
        _holidays = holidays;
        _user = user;
    }

    /// <summary>The employee's own leave balance for a working year (January to December).</summary>
    /// <param name="year">The working year (default: the current one).</param>
    [HttpGet("leave-balance")]
    public async Task<ActionResult<LeaveBalanceItem>> LeaveBalance(int? year, CancellationToken cancellationToken)
    {
        if (_user.EmployeeId is not { } employeeId)
        {
            return NotLinked();
        }

        return await _balances.GetAsync(employeeId, year is > 0 and < 10000 ? year.Value : DateTime.Today.Year, cancellationToken) is { } balance ? balance : NotFound();
    }

    /// <param name="from">Leaves that end on or after this date.</param>
    /// <param name="to">Leaves that start on or before this date.</param>
    /// <param name="type">Annual, Sick, Unpaid or Other.</param>
    /// <param name="page">The 1-based page (default 1). A page past the end answers the last page.</param>
    /// <param name="pageSize">Leaves per page (default 20, at most 200).</param>
    [HttpGet("leaves")]
    public async Task<ActionResult<PagedResult<LeaveListItem>>> Leaves(DateTime? from, DateTime? to, string? type, int page, int pageSize, CancellationToken cancellationToken)
    {
        if (_user.EmployeeId is not { } employeeId)
        {
            return NotLinked();
        }

        return await _leaves.ListAsync(new LeaveFilter(employeeId, null, from, to, type, page <= 0 ? 1 : page, pageSize), cancellationToken);
    }

    /// <summary>
    /// Asks for a leave. It is for the signed-in employee whatever <c>employeeId</c> the body says, and waits for their manager (or HR) to approve it;
    /// it is held to the same rules as a leave HR saves.
    /// </summary>
    [HttpPost("leave-requests")]
    public async Task<ActionResult<CreatedResponse>> RequestLeave(LeaveInput input, CancellationToken cancellationToken)
    {
        if (_user.EmployeeId is not { } employeeId)
        {
            return NotLinked();
        }

        var result = await _requests.RequestAsync(employeeId, input, cancellationToken);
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

    /// <summary>The employee's own requests for a leave, newest first.</summary>
    /// <param name="page">The 1-based page (default 1). A page past the end answers the last page.</param>
    /// <param name="pageSize">Requests per page (default 20, at most 200).</param>
    [HttpGet("leave-requests")]
    public async Task<ActionResult<PagedResult<LeaveRequestItem>>> LeaveRequests(int page, int pageSize, CancellationToken cancellationToken)
    {
        if (_user.EmployeeId is not { } employeeId)
        {
            return NotLinked();
        }

        return await _requests.ListMineAsync(employeeId, page <= 0 ? 1 : page, pageSize, cancellationToken);
    }

    /// <param name="year">The calendar year (default: the current one).</param>
    [HttpGet("holidays")]
    public async Task<IReadOnlyList<HolidayItem>> Holidays(int? year, CancellationToken cancellationToken)
        => await _holidays.ListAsync(year is > 0 and < 10000 ? year.Value : DateTime.Today.Year, cancellationToken);

    /// <summary>The years that have at least one holiday, latest first.</summary>
    [HttpGet("holidays/years")]
    public async Task<IReadOnlyList<int>> HolidayYears(CancellationToken cancellationToken)
        => await _holidays.ListYearsAsync(cancellationToken);

    private ObjectResult NotLinked() =>
        Problem(statusCode: StatusCodes.Status403Forbidden, title: "Your account is not linked to an employee (no employee_id claim), so there is no record of yours to show.");
}
