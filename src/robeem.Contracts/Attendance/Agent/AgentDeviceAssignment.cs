namespace robeem.Contracts.Attendance.Agent;

/// <summary>One machine an agent reads.</summary>
public sealed class AgentDeviceAssignment
{
    /// <summary>Gets the server's id of the device: sent back with its punches and its status. (The vendor's id is unique only within an integration.)</summary>
    public int DeviceId { get; init; }

    /// <summary>Gets the id the machine is registered under, for display and logs.</summary>
    public string ExternalDeviceId { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the agent's driver for the machine, e.g. <c>zkteco</c>.</summary>
    public string DriverKey { get; init; } = string.Empty;

    public string Host { get; init; } = string.Empty;

    /// <summary>Gets the TCP port; null means the driver's usual one.</summary>
    public int? Port { get; init; }

    /// <summary>Gets the IANA time zone the machine's clock is in.</summary>
    public string TimeZoneId { get; init; } = string.Empty;

    /// <summary>
    /// Gets how many days of the machine's punches the agent looks back over and remembers; 0 means no limit. A server that does not send
    /// it (an older one) leaves the default.
    /// </summary>
    public int PunchMemoryDays { get; init; } = AgentProtocol.DefaultPunchMemoryDays;
}
