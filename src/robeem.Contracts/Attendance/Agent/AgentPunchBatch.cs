namespace robeem.Contracts.Attendance.Agent;

/// <summary>Punches an agent took from one machine.</summary>
public sealed class AgentPunchBatch
{
    /// <summary>Gets the server's id of the device, as <see cref="AgentDeviceAssignment.DeviceId"/> gave it.</summary>
    public int DeviceId { get; init; }

    /// <summary>Gets when the agent took the punches from the machine.</summary>
    public DateTimeOffset ExtractedAt { get; init; }

    public IReadOnlyList<AgentPunch> Punches { get; init; } = [];
}
