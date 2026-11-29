using System.Globalization;
using robeem.Contracts.HR.Leaves;

namespace robeem.Web.Models;

/// <summary>One page of the requests for a leave an approver may decide.</summary>
public sealed class LeaveRequestsQueueViewModel
{
    public const int DefaultPageSize = 20;

    /// <summary>Gets the page sizes the user can choose from.</summary>
    public static IReadOnlyList<int> PageSizes { get; } = [10, DefaultPageSize, 50, 100, 200];

    public IReadOnlyList<LeaveRequestItem> Requests { get; init; } = Array.Empty<LeaveRequestItem>();

    /// <summary>Gets the 1-based page shown.</summary>
    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = DefaultPageSize;

    /// <summary>Gets the number of requests waiting, on every page together.</summary>
    public int Total { get; init; }

    /// <summary>Gets what the pager needs: the page, and the page size every link keeps.</summary>
    public PagerModel Pager => new()
    {
        Page = Page,
        PageSize = PageSize,
        Total = Total,
        RouteValues = new Dictionary<string, string?> { ["pageSize"] = PageSize.ToString(CultureInfo.InvariantCulture) },
    };
}
