using robeem.Contracts.HR.Holidays;

namespace robeem.Web.Models;

/// <summary>The holidays of one year and the years that have any, to read.</summary>
public sealed class MyHolidaysViewModel
{
    public int Year { get; init; }

    public IReadOnlyList<int> Years { get; init; } = Array.Empty<int>();

    public IReadOnlyList<HolidayItem> Holidays { get; init; } = Array.Empty<HolidayItem>();
}
