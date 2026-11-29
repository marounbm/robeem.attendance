namespace robeem.Contracts.Attendance;

/// <summary>
/// The choices of one employee's pay period saved as a draft, so the work can be left and taken up again. It replaces every draft of the period.
/// A draft is not a decision: it adds no leave and changes no total of the report until the lines are approved
/// (<see cref="CompensationDecisionRequest"/>). The lines are checked as a decision's are; nothing is saved when any is refused.
/// </summary>
public sealed class CompensationDraftRequest
{
    public int EmployeeId { get; init; }

    /// <summary>Gets the first day of the pay period the lines belong to.</summary>
    public DateTime PeriodStart { get; init; }

    /// <summary>Gets the draft of each line, as a decision is given (<see cref="CompensationLineDecision"/>); a line left out has no draft.</summary>
    public IReadOnlyList<CompensationLineDecision> Lines { get; init; } = Array.Empty<CompensationLineDecision>();
}
