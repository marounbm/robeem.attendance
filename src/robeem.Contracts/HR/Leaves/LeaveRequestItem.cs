namespace robeem.Contracts.HR.Leaves;

/// <summary>One request for a leave as listed, to the employee who asked or to the approver who decides.</summary>
public sealed class LeaveRequestItem
{
    public int Id { get; init; }

    public int EmployeeId { get; init; }

    public string EmployeeNumber { get; init; } = string.Empty;

    public string EmployeeName { get; init; } = string.Empty;

    public string LeaveType { get; init; } = string.Empty;

    public DateTime StartDate { get; init; }

    public DateTime EndDate { get; init; }

    public bool IsPartDay { get; init; }

    public string StartTime { get; init; } = string.Empty;

    public string EndTime { get; init; } = string.Empty;

    /// <summary>Gets what the employee said about it.</summary>
    public string? Notes { get; init; }

    /// <summary>Gets who entered the request for the employee (their manager, or HR); null when the employee asked for themselves.</summary>
    public string? RequestedByName { get; init; }

    /// <summary>Gets <c>Pending</c>, <c>Approved</c> or <c>Rejected</c>.</summary>
    public string Status { get; init; } = "Pending";

    /// <summary>Gets when the request was made.</summary>
    public DateTime RequestedOn { get; init; }

    public string? DecidedByName { get; init; }

    public DateTime? DecidedOn { get; init; }

    /// <summary>Gets what the approver said.</summary>
    public string? DecisionNote { get; init; }
}
