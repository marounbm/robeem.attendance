namespace robeem.Application.HR.Leaves;

/// <summary>Who is deciding a request: their employee id (0 for HR with no employee of their own), and whether they act as a manager, as HR, or both.</summary>
public sealed record LeaveApprover(int EmployeeId, bool IsManager, bool IsHr);
