using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using robeem.Contracts.HR.Leaves;
using robeem.Web.Actors;
using robeem.Web.ApiClients;
using robeem.Web.Models;

namespace robeem.Web.Controllers;

/// <summary>The requests for a leave the user may decide: a manager their direct reports', HR everyone's. Approving adds the leave.</summary>
[RequiresEmployee(HrExempt = true)]
public sealed class LeaveRequestsController : Controller
{
    private readonly ILeaveRequestsApiClient _requests;

    public LeaveRequestsController(ILeaveRequestsApiClient requests)
    {
        _requests = requests;
    }

    /// <summary>The pending requests, oldest first, a page at a time. The paging and who sees what are done by robeem.Api.</summary>
    [HttpGet]
    public async Task<IActionResult> Index(int page, int pageSize, CancellationToken cancellationToken)
    {
        var size = LeaveRequestsQueueViewModel.PageSizes.Contains(pageSize) ? pageSize : LeaveRequestsQueueViewModel.DefaultPageSize;
        var result = await _requests.ListPendingAsync(Math.Max(page, 1), size, cancellationToken);
        return View(new LeaveRequestsQueueViewModel { Requests = result.Items, Page = result.Page, PageSize = size, Total = result.Total });
    }

    /// <summary>
    /// The user's team (a manager's direct reports, HR's everyone) with each employee's leave balance for the working year: allowed, taken, left and other
    /// leave. Which employees the user may see is decided by robeem.Api.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Team(int? year, string? search, bool includeInactive, int page, int pageSize, CancellationToken cancellationToken)
    {
        var size = LeaveBalancesViewModel.PageSizes.Contains(pageSize) ? pageSize : LeaveBalancesViewModel.DefaultPageSize;
        var shown = year is > 0 and < 10000 ? year.Value : DateTime.Today.Year;
        var result = await _requests.ListTeamBalancesAsync(shown, search, null, includeInactive, Math.Max(page, 1), size, cancellationToken);
        return View(new LeaveBalancesViewModel
        {
            Balances = result.Items,
            Year = shown,
            Search = search,
            IncludeInactive = includeInactive,
            Page = result.Page,
            PageSize = size,
            Total = result.Total,
        });
    }

    /// <summary>The leaves of the user's team in a working year, newest first; for one employee, with their balance (days allowed, taken and left).</summary>
    [HttpGet]
    public async Task<IActionResult> TeamLeaves(int? employeeId, int? year, int page, int pageSize, CancellationToken cancellationToken)
    {
        var size = TeamLeavesViewModel.PageSizes.Contains(pageSize) ? pageSize : TeamLeavesViewModel.DefaultPageSize;
        var shown = year is > 0 and < 10000 ? year.Value : DateTime.Today.Year;
        var result = await _requests.ListTeamLeavesAsync(employeeId, shown, Math.Max(page, 1), size, cancellationToken);
        LeaveBalanceItem? balance = null;
        if (employeeId is { } id)
        {
            // An inactive employee still has leaves to read; the Api answers nobody for someone the user may not see.
            balance = (await _requests.ListTeamBalancesAsync(shown, null, id, true, 1, 1, cancellationToken)).Items.FirstOrDefault();
        }

        return View(new TeamLeavesViewModel
        {
            Leaves = result.Items,
            EmployeeId = employeeId,
            Balance = balance,
            Year = shown,
            Page = result.Page,
            PageSize = size,
            Total = result.Total,
        });
    }

    /// <summary>With an employee, the form to apply for a leave on their behalf; without one, the employees the user may choose (a manager's direct reports, or a search for HR).</summary>
    [HttpGet]
    public async Task<IActionResult> Apply(int? employeeId, string? search, CancellationToken cancellationToken)
    {
        if (employeeId is { } id)
        {
            if (await _requests.GetApplicantAsync(id, cancellationToken) is not { } employee)
            {
                return NotFound();
            }

            return View(new LeaveFormViewModel
            {
                Input = new LeaveInput { EmployeeId = id },
                EmployeeNumber = employee.EmployeeNumber,
                EmployeeName = employee.Name,
            });
        }

        return View(new LeaveFormViewModel { Search = search, Matches = await _requests.FindApplicantsAsync(search, cancellationToken) });
    }

    /// <summary>Applies for the leave on the employee's behalf. The user holds the approval step, so it is approved at once; the Api refuses what is not valid.</summary>
    [HttpPost]
    public async Task<IActionResult> Apply(LeaveFormViewModel model, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid)
        {
            var result = await _requests.ApplyOnBehalfAsync(model.Input, cancellationToken);
            if (result.Succeeded)
            {
                TempData["StatusMessage"] = "The leave was added for the employee. It is recorded as a request you entered for them, approved.";
                return RedirectToAction(nameof(Index));
            }

            foreach (var (field, message) in result.Errors)
            {
                // An empty field is a model-level error (shown in the validation summary).
                ModelState.AddModelError(field.Length == 0 ? string.Empty : $"{nameof(LeaveFormViewModel.Input)}.{field}", message);
            }
        }

        // The employee's name and number are not posted back, so they are read again to show the form.
        if (model.Input.EmployeeId > 0 && await _requests.GetApplicantAsync(model.Input.EmployeeId, cancellationToken) is { } employee)
        {
            model.EmployeeNumber = employee.EmployeeNumber;
            model.EmployeeName = employee.Name;
        }

        return View(model);
    }

    /// <summary>
    /// Applies for a leave of the whole day on the employee's behalf, in one step, from the page of a day nobody punched on. It is the same request as
    /// <see cref="Apply(LeaveFormViewModel, CancellationToken)"/> makes, approved at once, so the day is settled again and its no-show is excused; the Api refuses
    /// what is not valid (for instance a leave that overlaps another). The person returns to the day, still opened from the list it came from.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> ApplyForDay(int employeeId, DateTime date, string? leaveType, CancellationToken cancellationToken, RecordListContext? list = null)
    {
        var input = new LeaveInput
        {
            EmployeeId = employeeId,
            LeaveType = string.IsNullOrWhiteSpace(leaveType) ? "Annual" : leaveType,
            StartDate = date.Date,
            EndDate = date.Date,
            Notes = $"Applied from the attendance of {date:yyyy-MM-dd}, a day with no punch.",
        };
        var result = await _requests.ApplyOnBehalfAsync(input, cancellationToken);
        TempData[result.Succeeded ? "StatusMessage" : "ErrorMessage"] = result.Succeeded
            ? $"A {input.LeaveType.ToLowerInvariant()} leave was added for {date:yyyy-MM-dd}. The day was calculated again."
            : string.Join(" ", result.Errors.Values);

        var values = list is { Position: > 0 } ? list.ToDayValues(list.Position).ToDictionary(v => v.Key, v => (object?)v.Value) : new Dictionary<string, object?>();
        values["employeeId"] = employeeId;
        values["date"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return RedirectToAction("Day", "Records", values);
    }

    /// <summary>Approves or rejects a request. The Api checks the user may, and that a rejection says why; the page and size are the queue as it was.</summary>
    [HttpPost]
    public async Task<IActionResult> Decide(int id, bool approved, string? note, int page, int pageSize, CancellationToken cancellationToken)
    {
        var result = await _requests.DecideAsync(id, new LeaveRequestDecision { Approved = approved, Note = note }, cancellationToken);
        if (result.NotFound)
        {
            return NotFound();
        }

        TempData[result.Succeeded ? "StatusMessage" : "ErrorMessage"] = result.Succeeded
            ? approved ? "The request was approved and the leave was added." : "The request was rejected."
            : string.Join(" ", result.Errors.Values);

        // Back to the queue as it was; a page that is now past the end is answered with the last one.
        return RedirectToAction(nameof(Index), new { page, pageSize });
    }
}
