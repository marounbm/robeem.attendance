namespace robeem.Contracts.Attendance.Agent;

/// <summary>One punch as the machine holds it: who, when (the machine's own clock, no offset) and, when the machine labels it, what kind.</summary>
public sealed class AgentPunch
{
    /// <summary>Gets an id the agent made from the machine's record, stable across reads of the same punch.</summary>
    public string TransactionId { get; init; } = string.Empty;

    /// <summary>Gets the user id as the machine holds it.</summary>
    public string EmployeeId { get; init; } = string.Empty;

    /// <summary>Gets the time on the machine's clock, <c>yyyy-MM-ddTHH:mm:ss</c>, with no offset: the device's time zone says which instant it is.</summary>
    public string Timestamp { get; init; } = string.Empty;

    /// <summary>Gets <c>IN</c>, <c>OUT</c>, <c>BREAKOUT</c> or <c>BREAKIN</c> when the machine labels the punch; null when it does not or the label is not one of those.</summary>
    public string? Type { get; init; }
}
