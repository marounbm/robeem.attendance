using robeem.Contracts.HR.Leaves;

namespace robeem.Web.Models;

/// <summary>The form an employee fills in to ask for a leave. Who it is for is the signed-in employee, never a field.</summary>
public sealed class LeaveRequestFormViewModel
{
    public LeaveInput Input { get; set; } = new();
}
