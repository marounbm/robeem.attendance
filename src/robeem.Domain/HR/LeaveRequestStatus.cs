namespace robeem.DataModel
{
    /// <summary>Where an employee's request for a leave stands.</summary>
    public enum LeaveRequestStatus
    {
        /// <summary>Waiting for the employee's manager, or HR, to decide.</summary>
        Pending = 0,

        /// <summary>Approved: the leave was added to the employee's leaves.</summary>
        Approved = 1,

        /// <summary>Turned down; no leave was added.</summary>
        Rejected = 2,
    }
}
