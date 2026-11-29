using System.Globalization;
using robeem.Contracts.HR.Leaves;

namespace robeem.Web.Models;

/// <summary>One page of the leaves of the user's team in a working year, and, for one employee, their balance for the year.</summary>
public sealed class TeamLeavesViewModel
{
    public const int DefaultPageSize = 20;

    /// <summary>Gets the page sizes the user can choose from.</summary>
    public static IReadOnlyList<int> PageSizes { get; } = [10, DefaultPageSize, 50, 100, 200];

    public IReadOnlyList<LeaveListItem> Leaves { get; init; } = Array.Empty<LeaveListItem>();

    /// <summary>Gets the employee the list is limited to, if any.</summary>
    public int? EmployeeId { get; init; }

    /// <summary>Gets the balance of that employee for the year; null when the list is not of one employee, or the user may not see them.</summary>
    public LeaveBalanceItem? Balance { get; init; }

    /// <summary>Gets the working year shown: its calendar year, 1 January to 31 December.</summary>
    public int Year { get; init; } = DateTime.Today.Year;

    /// <summary>Gets the 1-based page shown.</summary>
    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = DefaultPageSize;

    /// <summary>Gets the number of leaves in the year, on every page together.</summary>
    public int Total { get; init; }

    /// <summary>Gets what the pager needs: the page, and the filters that every page link keeps.</summary>
    public PagerModel Pager => new()
    {
        Page = Page,
        PageSize = PageSize,
        Total = Total,
        RouteValues = ForYear(Year),
    };

    /// <summary>Gets the route values of this list in another year, filters kept, from the first page.</summary>
    public Dictionary<string, string?> ForYear(int year)
    {
        var values = new Dictionary<string, string?>
        {
            ["year"] = year.ToString(CultureInfo.InvariantCulture),
            ["pageSize"] = PageSize.ToString(CultureInfo.InvariantCulture),
        };
        if (EmployeeId is { } id)
        {
            values["employeeId"] = id.ToString(CultureInfo.InvariantCulture);
        }

        return values;
    }
}
