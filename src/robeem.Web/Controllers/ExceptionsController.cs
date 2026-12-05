using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using robeem.Contracts.Attendance;
using robeem.Web.Actors;
using robeem.Web.ApiClients;
using robeem.Web.Models;
using robeem.Web.Navigation;

namespace robeem.Web.Controllers;

/// <summary>
/// Putting a day with exceptions right: the Correct page shows every punch of the day, and a break, short-day or no-show exception can be accepted. The
/// days with an open exception are listed on the Attendance screen (<see cref="RecordsController"/>), filtered to them.
/// </summary>
[RequiresEmployee(HrExempt = true)]
public sealed class ExceptionsController : Controller
{
    private readonly IExceptionsApiClient _exceptions;
    private readonly ICorrectionsApiClient _corrections;
    private readonly ICurrentActor _actor;

    public ExceptionsController(IExceptionsApiClient exceptions, ICorrectionsApiClient corrections, ICurrentActor actor)
    {
        _exceptions = exceptions;
        _corrections = corrections;
        _actor = actor;
    }

    /// <summary>
    /// Every punch of one day, to put it right: change a punch's type, add a missing one, or ignore one that should not count. The user's own
    /// day, or, for their manager or HR, another employee's (<paramref name="employeeId"/>).
    /// </summary>
    [HttpGet]
    [RequiresEmployee]
    public async Task<IActionResult> Correct(DateTime date, int? employeeId, bool fromDay, CancellationToken cancellationToken, RecordListContext? list = null, bool fromMine = false)
    {
        if (await _corrections.GetDayAsync(date, OtherThanSelf(employeeId), cancellationToken) is not { } day)
        {
            return NotFound();
        }

        var form = DayCorrectionForm.For(day);
        if (day.Draft is { } draft)
        {
            form.WithDraft(draft);
        }

        form.FromDay = fromDay;
        form.FromMine = fromMine;
        return View(new DayCorrectionViewModel { Day = day, Form = form, List = FromList(list) });
    }

    /// <summary>Sends the edits of the day for approval, all together, with one reason.</summary>
    [HttpPost]
    [RequiresEmployee]
    public async Task<IActionResult> Correct(DayCorrectionForm form, CancellationToken cancellationToken, RecordListContext? list = null)
    {
        var employeeId = OtherThanSelf(form.EmployeeId);
        var result = await _corrections.ProposeDayAsync(
            new DayCorrectionRequest { EmployeeId = employeeId, Date = form.Date.Date, Justification = form.Justification ?? string.Empty, Edits = form.ToEdits() },
            cancellationToken);
        if (result.Succeeded)
        {
            TempData["StatusMessage"] = form.Outcome switch
            {
                DayCorrectionOutcome.AppliedAtOnce => "The corrections were applied and the day was calculated again.",
                DayCorrectionOutcome.AwaitsManager => "The corrections were sent for the employee. They now wait for the employee's manager to decide, all together.",
                DayCorrectionOutcome.AwaitsHr => "The corrections were sent for the employee. They now wait for HR to decide, all together.",
                _ => "Your corrections were sent. They now wait for the approver's decision, all together.",
            };

            // An employee corrects their own day from My attendance, and returns there: they have no Attendance screen.
            if (form.FromMine)
            {
                return RedirectToAction("Index", "MyAttendance", DayCorrectionViewModel.MyAttendanceValues(form.Date).ToDictionary(v => v.Key, v => (object?)v.Value));
            }

            var dayOf = employeeId ?? _actor.Effective?.EmployeeId;
            return form.FromDay && dayOf is { } dayEmployeeId
                ? RedirectToDay(dayEmployeeId, form.Date, FromList(list))
                : RedirectToDaysWithExceptions(dayOf, form.Date);
        }

        // Back to the page with what was typed, and why it was refused.
        if (await _corrections.GetDayAsync(form.Date.Date, employeeId, cancellationToken) is not { } day)
        {
            return NotFound();
        }

        foreach (var message in result.Messages)
        {
            ModelState.AddModelError(string.Empty, message);
        }

        return View(new DayCorrectionViewModel { Day = day, Form = form.WithPunchesOf(day), List = FromList(list) });
    }

    /// <summary>
    /// Keeps what is on the page as the user's draft, without sending it. A draft is not held to what sending is held to: it may be unfinished, or
    /// raise a new exception, which would stop it from being sent. The page is shown again with the draft.
    /// </summary>
    [HttpPost]
    [RequiresEmployee]
    public async Task<IActionResult> SaveDraft(DayCorrectionForm form, CancellationToken cancellationToken, RecordListContext? list = null)
    {
        var employeeId = OtherThanSelf(form.EmployeeId);
        var edits = form.ToEdits();
        var result = await _corrections.SaveDayDraftAsync(
            new DayCorrectionRequest { EmployeeId = employeeId, Date = form.Date.Date, Justification = form.Justification ?? string.Empty, Edits = edits },
            cancellationToken);
        if (await _corrections.GetDayAsync(form.Date.Date, employeeId, cancellationToken) is not { } day)
        {
            return NotFound();
        }

        if (result.Succeeded)
        {
            TempData["StatusMessage"] = edits.Count == 0 && string.IsNullOrWhiteSpace(form.Justification)
                ? "There was nothing to keep, so no draft is saved."
                : "Your draft was saved. Nothing was sent for approval.";
        }

        foreach (var message in result.Messages)
        {
            ModelState.AddModelError(string.Empty, message);
        }

        return View(nameof(Correct), new DayCorrectionViewModel { Day = day, Form = form.WithPunchesOf(day), List = FromList(list) });
    }

    /// <summary>A manager or HR accepts a break exception as it is. The reason is required; the Api checks the user may.</summary>
    [HttpPost]
    [RequiresEmployee]
    public async Task<IActionResult> Accept(int exceptionId, string? reason, CancellationToken cancellationToken, int? dayEmployeeId = null, DateTime? dayDate = null, RecordListContext? list = null)
    {
        var result = await _exceptions.AcceptAsync(
            exceptionId,
            new AcceptExceptionRequest { Reason = reason ?? string.Empty, IsHrDecision = _actor.IsInRole(NavigationMenu.Hr) },
            cancellationToken);

        TempData[result.Succeeded ? "StatusMessage" : "ErrorMessage"] = result.Succeeded
            ? "The exception was accepted. The day was calculated again."
            : result.MessageText;

        // Accepted from a day's own page: back to that day, still opened from the list it came from.
        return dayEmployeeId is { } employeeId && dayDate is { } date
            ? RedirectToDay(employeeId, date, list)
            : RedirectToDaysWithExceptions(null, null);
    }

    /// <summary>The list a day was opened from, only when it says where the day sat in it: otherwise there is no list to carry.</summary>
    private static RecordListContext? FromList(RecordListContext? list) => list is { Position: > 0 } ? list : null;

    /// <summary>The Attendance list narrowed to the days with an open exception: of the employee and in the month of the date, when the caller has them.</summary>
    private RedirectToActionResult RedirectToDaysWithExceptions(int? employeeId, DateTime? date) =>
        RedirectToAction("Index", "Records", DayCorrectionViewModel.DaysWithExceptionsValues(employeeId, date).ToDictionary(v => v.Key, v => (object?)v.Value));

    /// <summary>The employee to name to the Api: null for the acting user's own day, so that a day is only ever "on behalf" when it is someone else's.</summary>
    private int? OtherThanSelf(int? employeeId) => employeeId is { } id && id != _actor.Effective?.EmployeeId ? id : null;

    private RedirectToActionResult RedirectToDay(int employeeId, DateTime date, RecordListContext? list = null)
    {
        var values = list is { Position: > 0 } ? list.ToDayValues(list.Position).ToDictionary(v => v.Key, v => (object?)v.Value) : new Dictionary<string, object?>();
        values["employeeId"] = employeeId;
        values["date"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return RedirectToAction("Day", "Records", values);
    }
}
