using System.ComponentModel.DataAnnotations;

namespace robeem.Contracts.HR.Leaves;

/// <summary>An approver's answer to a request for a leave.</summary>
public sealed class LeaveRequestDecision
{
    /// <summary>Gets or sets a value indicating whether the leave is approved (true) or rejected (false).</summary>
    public bool Approved { get; set; }

    /// <summary>Gets or sets what the approver says to the employee. Required to reject.</summary>
    [StringLength(500)]
    public string? Note { get; set; }
}
