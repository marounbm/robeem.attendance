namespace robeem.Application.HR.Leaves;

/// <summary>
/// What a page of leave balances is filtered by. <paramref name="Year"/> is the working year (January to December); <paramref name="Search"/> matches the
/// employee's number or name, ignoring case; inactive employees are left out unless <paramref name="IncludeInactive"/>. <paramref name="Page"/> is 1-based.
/// <paramref name="ManagerId"/> keeps only the direct reports of that manager, and <paramref name="EmployeeId"/> only that employee.
/// </summary>
public sealed record LeaveBalanceFilter(int Year, string? Search, bool IncludeInactive, int Page, int PageSize, int? ManagerId = null, int? EmployeeId = null);
