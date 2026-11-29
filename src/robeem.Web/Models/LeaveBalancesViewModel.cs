using System.Globalization;
using robeem.Contracts.HR.Leaves;

namespace robeem.Web.Models;

/// <summary>One page of the employees with their leave balance for a working year (January to December), and the filters that chose them.</summary>
public sealed class LeaveBalancesViewModel
{
    public const int DefaultPageSize = 20;

    /// <summary>Gets the page sizes the user can choose from.</summary>
    public static IReadOnlyList<int> PageSizes { get; } = [10, DefaultPageSize, 50, 100, 200];

    public IReadOnlyList<LeaveBalanceItem> Balances { get; init; } = Array.Empty<LeaveBalanceItem>();

    /// <summary>Gets the working year shown: its calendar year, 1 January to 31 December.</summary>
    public int Year { get; init; } = DateTime.Today.Year;

    public string? Search { get; init; }

    public bool IncludeInactive { get; init; }

    /// <summary>Gets the 1-based page shown.</summary>
    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = DefaultPageSize;

    /// <summary>Gets the number of employees that match the filters, on every page together.</summary>
    public int Total { get; init; }

    /// <summary>Gets what the pager needs: the page, and the filters that every page link keeps.</summary>
    public PagerModel Pager => new()
    {
        Page = Page,
        PageSize = PageSize,
        Total = Total,
        RouteValues = FilterValues(Year),
    };

    /// <summary>Gets the route values of this list in another year, filters kept, from the first page.</summary>
    public Dictionary<string, string?> ForYear(int year) => FilterValues(year);

    private Dictionary<string, string?> FilterValues(int year)
    {
        var values = new Dictionary<string, string?>
        {
            ["year"] = year.ToString(CultureInfo.InvariantCulture),
            ["pageSize"] = PageSize.ToString(CultureInfo.InvariantCulture),
        };
        if (!string.IsNullOrWhiteSpace(Search))
        {
            values["search"] = Search;
        }

        if (IncludeInactive)
        {
            values["includeInactive"] = "true";
        }

        return values;
    }
}
