using Microsoft.AspNetCore.Mvc;
using robeem.Contracts.Attendance;
using robeem.Contracts.HR.Employees;
using robeem.Web.ApiClients;
using robeem.Web.Models;

namespace robeem.Web.Controllers;

public sealed class EmployeesController : Controller
{
    private const string StatusMessageKey = "StatusMessage";

    private readonly IEmployeesApiClient _employees;
    private readonly IRecordsApiClient _records;

    public EmployeesController(IEmployeesApiClient employees, IRecordsApiClient records)
    {
        _employees = employees;
        _records = records;
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? search, bool includeInactive, int page, int pageSize, string? sort, string? dir, CancellationToken cancellationToken)
    {
        var size = EmployeeIndexViewModel.PageSizes.Contains(pageSize) ? pageSize : EmployeeIndexViewModel.DefaultPageSize;

        // By employee number, ascending, unless a known column and direction are asked for.
        var field = Enum.TryParse<EmployeeSortField>(sort, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) ? parsed : EmployeeSortField.Number;
        var descending = string.Equals(dir, "desc", StringComparison.OrdinalIgnoreCase);
        var result = await _employees.ListAsync(search, includeInactive, Math.Max(page, 1), size, field, descending, cancellationToken);
        return View(new EmployeeIndexViewModel
        {
            Employees = result.Items,
            Search = search,
            IncludeInactive = includeInactive,
            Page = result.Page,
            PageSize = size,
            Total = result.Total,
            Sort = field,
            Descending = descending,
        });
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        var schedules = await _employees.ListSchedulesAsync(cancellationToken);
        return View(new EmployeeFormViewModel
        {
            Input = new EmployeeInput { TimeScheduleId = schedules.FirstOrDefault()?.Id },
            Schedules = schedules,
            Managers = await _employees.ListManagerOptionsAsync(null, cancellationToken),
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create(EmployeeFormViewModel model, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid)
        {
            var result = await _employees.CreateAsync(model.Input, cancellationToken);
            if (result.Succeeded)
            {
                TempData[StatusMessageKey] = $"Employee {model.Input.FirstName} {model.Input.LastName} was added.";
                return RedirectToAction(nameof(Index));
            }

            AddErrors(result);
        }

        model.Schedules = await _employees.ListSchedulesAsync(cancellationToken);
        model.Managers = await _employees.ListManagerOptionsAsync(null, cancellationToken);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var input = await _employees.GetAsync(id, cancellationToken);
        if (input is null)
        {
            return NotFound();
        }

        // Fetch recent attendance records (last 30 days)
        var from = DateTime.Today.AddDays(-30);
        var recentRecords = (await _records.ListAsync(from, DateTime.Today, id, null, false, 1, 31, RecordSortField.Date, true, null, null, null, null, null, cancellationToken)).Items;

        return View(new EmployeeFormViewModel
        {
            Id = id,
            Input = input,
            Schedules = await _employees.ListSchedulesAsync(cancellationToken),
            Managers = await _employees.ListManagerOptionsAsync(id, cancellationToken),
            RecentAttendanceRecords = recentRecords.OrderByDescending(r => r.AttendanceDate).ToList(),
        });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, EmployeeFormViewModel model, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid)
        {
            var result = await _employees.UpdateAsync(id, model.Input, cancellationToken);
            if (result.NotFound)
            {
                return NotFound();
            }

            if (result.Succeeded)
            {
                TempData[StatusMessageKey] = $"Employee {model.Input.FirstName} {model.Input.LastName} was updated.";
                return RedirectToAction(nameof(Index));
            }

            AddErrors(result);
        }

        model.Id = id;
        model.Managers = await _employees.ListManagerOptionsAsync(id, cancellationToken);
        model.Schedules = await _employees.ListSchedulesAsync(cancellationToken);
        return View(model);
    }

    private void AddErrors(EmployeeSaveResult result)
    {
        foreach (var (field, message) in result.Errors)
        {
            // An empty field is a model-level error (shown in the validation summary).
            var key = field.Length == 0 ? string.Empty : $"{nameof(EmployeeFormViewModel.Input)}.{field}";
            ModelState.AddModelError(key, message);
        }
    }
}
