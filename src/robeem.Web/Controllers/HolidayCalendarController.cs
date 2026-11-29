using Microsoft.AspNetCore.Mvc;
using robeem.Web.Actors;
using robeem.Web.ApiClients;
using robeem.Web.Models;

namespace robeem.Web.Controllers;

/// <summary>The company's public holidays, a year at a time, to read. HR keeps them on the Holidays screen.</summary>
[RequiresEmployee]
public sealed class HolidayCalendarController : Controller
{
    private readonly IMyApiClient _my;

    public HolidayCalendarController(IMyApiClient my)
    {
        _my = my;
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? year, CancellationToken cancellationToken)
    {
        var shown = year is > 0 and < 10000 ? year.Value : DateTime.Today.Year;
        var years = (await _my.ListHolidayYearsAsync(cancellationToken)).Append(shown).Append(DateTime.Today.Year).Distinct().OrderBy(y => y).ToList();
        return View(new MyHolidaysViewModel
        {
            Year = shown,
            Years = years,
            Holidays = await _my.ListHolidaysAsync(shown, cancellationToken),
        });
    }
}
