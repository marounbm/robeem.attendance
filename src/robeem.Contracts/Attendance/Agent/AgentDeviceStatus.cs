namespace robeem.Contracts.Attendance.Agent;

/// <summary>What an agent found out about one machine.</summary>
public sealed class AgentDeviceStatus
{
    /// <summary>Gets the server's id of the device, as <see cref="AgentDeviceAssignment.DeviceId"/> gave it.</summary>
    public int DeviceId { get; init; }

    /// <summary>Gets <see cref="AgentProtocol.Connected"/> or <see cref="AgentProtocol.Unreachable"/>.</summary>
    public string State { get; init; } = AgentProtocol.Unreachable;

    /// <summary>Gets one of <see cref="AgentProtocol.ErrorCodes"/> when the machine was unreachable; null otherwise.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>Gets the machine's firmware version, when it told.</summary>
    public string? Firmware { get; init; }
}
