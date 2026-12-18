namespace robeem.Application.Attendance;

/// <summary>What <see cref="IAttendanceApprovalReconciler"/> changed.</summary>
/// <param name="Queued">Pending review approvals it added for records waiting for review.</param>
/// <param name="SetAside">Pending review approvals it set aside because their record no longer waits.</param>
public sealed record ApprovalReconciliation(int Queued, int SetAside)
{
    public int Total => Queued + SetAside;
}
