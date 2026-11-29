using Microsoft.AspNetCore.Mvc;
using robeem.Contracts.HR.Leaves;
using robeem.Web.Actors;
using robeem.Web.ApiClients;
using robeem.Web.Models;

namespace robeem.Web.Controllers;

/// <summary>
/// The signed-in employee's own leaves, to read: a paged list, newest first, with their balance. They can ask for a leave, which their manager or HR
/// approves; HR adds and changes leaves on the Leaves screen.
/// </summary>
[RequiresEmployee]
public sealed class MyLeavesController : Controller
{
    private readonly IMyApiClient _my;

    public MyLeavesController(IMyApiClient my)
    {
        _my = my;
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? year, DateTime? from, DateTime? to, string? type, int page, int pageSize, CancellationToken cancellationToken)
    {
        var shown = year is > 0 and < 10000 ? year.Value : DateTime.Today.Year;
        var size = MyLeavesViewModel.PageSizes.Contains(pageSize) ? pageSize : MyLeavesViewModel.DefaultPageSize;
        var leaveType = type is not null && MyLeavesViewModel.LeaveTypes.Contains(type) ? type : null;
        var result = await _my.ListLeavesAsync(from, to, leaveType, Math.Max(page, 1), size, cancellationToken);
        return View(new MyLeavesViewModel
        {
            Leaves = result.Items,
            Balance = await _my.GetLeaveBalanceAsync(shown, cancellationToken),
            Year = shown,
            From = from,
            To = to,
            LeaveType = leaveType,
            Page = result.Page,
            PageSize = size,
            Total = result.Total,
        });
    }

    /// <summary>The form to ask for a leave. <paramref name="date"/> fills the first and last day, as when a day with no punch is looked at.</summary>
    [HttpGet]
    public IActionResult Apply(DateTime? date) =>
        View(new LeaveRequestFormViewModel { Input = new LeaveInput { StartDate = (date ?? DateTime.Today).Date, EndDate = (date ?? DateTime.Today).Date } });

    /// <summary>Sends the request to the employee's manager, or HR. It is held to the same rules as a leave HR saves; a refusal says which field.</summary>
    [HttpPost]
    public async Task<IActionResult> Apply(LeaveRequestFormViewModel model, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid)
        {
            var result = await _my.RequestLeaveAsync(model.Input, cancellationToken);
            if (result.Succeeded)
            {
                TempData["StatusMessage"] = "Your request was sent. It waits for your manager, or HR, to decide; if it is approved the leave is added.";
                return RedirectToAction(nameof(Requests));
            }

            foreach (var (field, message) in result.Errors)
            {
                // An empty field is a model-level error (shown in the validation summary).
                ModelState.AddModelError(field.Length == 0 ? string.Empty : $"{nameof(LeaveRequestFormViewModel.Input)}.{field}", message);
            }
        }

        return View(model);
    }

    /// <summary>The employee's own requests for a leave, newest first, with how each was decided.</summary>
    [HttpGet]
    public async Task<IActionResult> Requests(int page, int pageSize, CancellationToken cancellationToken)
    {
        var size = MyLeaveRequestsViewModel.PageSizes.Contains(pageSize) ? pageSize : MyLeaveRequestsViewModel.DefaultPageSize;
        var result = await _my.ListLeaveRequestsAsync(Math.Max(page, 1), size, cancellationToken);
        return View(new MyLeaveRequestsViewModel { Requests = result.Items, Page = result.Page, PageSize = size, Total = result.Total });
    }
}
