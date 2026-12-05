using Microsoft.AspNetCore.Mvc;
using robeem.Contracts.Attendance;
using robeem.Web.Actors;
using robeem.Web.ApiClients;
using robeem.Web.Models;

namespace robeem.Web.Controllers;

/// <summary>
/// The signed-in employee's own attendance over a period: their days with the totals, and their exceptions. Nothing is changed here; a day with an
/// exception has a Correct button that opens the Correct page (<see cref="ExceptionsController"/>) and returns to this page.
/// </summary>
[RequiresEmployee]
public sealed class MyAttendanceController : Controller
{
    private readonly IRecordsApiClient _records;
    private readonly IExceptionsApiClient _exceptions;
    private readonly ICurrentActor _actor;

    public MyAttendanceController(IRecordsApiClient records, IExceptionsApiClient exceptions, ICurrentActor actor)
    {
        _records = records;
        _exceptions = exceptions;
        _actor = actor;
    }

    /// <summary>
    /// The employee's days and exceptions between two dates (at most 92). With no dates it is the latest month that has a calculated day of theirs,
    /// whole, or the last 30 days when there is none yet.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(DateTime? from, DateTime? to, CancellationToken cancellationToken)
    {
        // Who the employee is: the actor's own employee, else the one person the Api offers (an employee is offered only themselves).
        var options = await _records.ListEmployeeOptionsAsync(cancellationToken);
        var mine = _actor.Effective?.EmployeeId is { } id ? id : options.Count == 1 ? options[0].Id : (int?)null;

        if (from is null && to is null && mine is { } own && await LatestDayAsync(own, cancellationToken) is { } latest)
        {
            from = new DateTime(latest.Year, latest.Month, 1);
            to = from.Value.AddMonths(1).AddDays(-1);
        }

        var (start, end, shortened) = EmployeeAttendanceViewModel.ClampRange(from, to);
        IReadOnlyList<RecordDayListItem> days = Array.Empty<RecordDayListItem>();
        IReadOnlyList<ExceptionListItem> exceptions = Array.Empty<ExceptionListItem>();
        if (mine is { } employee)
        {
            // The range is short enough for every day to fit on one page of the largest size.
            days = (await _records.ListAsync(start, end, employee, null, false, 1, 200, RecordSortField.Date, false, null, null, null, null, null, cancellationToken)).Items;
            exceptions = (await _exceptions.ListAsync("All", start, end, employee, 200, cancellationToken)).OrderBy(e => e.AttendanceDate).ThenBy(e => e.Id).ToList();
        }

        return View(new EmployeeAttendanceViewModel
        {
            Employees = options,
            EmployeeId = mine,
            From = start,
            To = end,
            RangeShortened = shortened,
            Days = days,
            Exceptions = exceptions,
        });
    }

    /// <summary>The date of the employee's latest calculated day, or null when none was calculated.</summary>
    private async Task<DateTime?> LatestDayAsync(int employeeId, CancellationToken cancellationToken)
    {
        var latest = await _records.ListAsync(null, null, employeeId, null, false, 1, 1, RecordSortField.Date, true, null, null, null, null, null, cancellationToken);
        return latest.Items.Count > 0 ? latest.Items[0].AttendanceDate.Date : null;
    }
}
