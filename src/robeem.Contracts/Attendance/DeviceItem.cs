namespace robeem.Contracts.Attendance;

/// <summary>A punch device of an integration.</summary>
public sealed class DeviceItem
{
    public int Id { get; init; }

    public int IntegrationId { get; init; }

    public string IntegrationName { get; init; } = string.Empty;

    /// <summary>Gets the number of vendor employee ids mapped to employees on this device.</summary>
    public int MappingCount { get; init; }

    /// <summary>Gets the id the vendor reports for the device. Unique within the integration.</summary>
    public string ExternalDeviceId { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the connection the device names; null when it uses the integration's default.</summary>
    public int? ConnectionId { get; init; }

    /// <summary>Gets the name of the connection the device is reached through: the one it names, else the integration's default.</summary>
    public string ConnectionName { get; init; } = string.Empty;

    /// <summary>Gets the name of the device's type, which is how the device refers to it; empty when it has none.</summary>
    public string DeviceType { get; init; } = string.Empty;

    /// <summary>Gets the machine model, e.g. U350; empty when not recorded.</summary>
    public string Model { get; init; } = string.Empty;

    /// <summary>Gets the version of the vendor's attendance software that collects from the device; empty when not recorded.</summary>
    public string SoftwareVersion { get; init; } = string.Empty;

    /// <summary>Gets the version of the vendor SDK the software uses; empty when not recorded.</summary>
    public string SdkVersion { get; init; } = string.Empty;

    /// <summary>Gets what the machine puts on each punch: <c>InOut</c>, <c>InOutAndBreak</c> or <c>None</c>.</summary>
    public string PunchTypes { get; init; } = "InOut";

    /// <summary>Gets the IANA time zone the device's local punch times are in, e.g. Asia/Beirut.</summary>
    public string TimeZoneId { get; init; } = string.Empty;

    public DateTime? LastSeenAt { get; init; }

    /// <summary>Gets the address an agent reaches the device at; empty when the device is not reached by an agent.</summary>
    public string Host { get; init; } = string.Empty;

    public int? Port { get; init; }

    /// <summary>Gets how many days of the machine's punches its agent looks back over and remembers; 0 means no limit.</summary>
    public int PunchMemoryDays { get; init; } = 730;

    /// <summary>Gets whether the agent could reach the device the last time it tried: <c>Unknown</c>, <c>Connected</c> or <c>Unreachable</c>.</summary>
    public string ConnectionState { get; init; } = "Unknown";

    /// <summary>Gets why the device could not be reached; empty while it can be.</summary>
    public string LastError { get; init; } = string.Empty;

    /// <summary>Gets when punches were last taken from the device.</summary>
    public DateTime? LastExtractionAt { get; init; }

    /// <summary>Gets how many punches the last extraction took.</summary>
    public int LastExtractionCount { get; init; }

    /// <summary>Gets how many punches have been taken from the device in all.</summary>
    public long TotalExtractedCount { get; init; }

    /// <summary>Gets the name of the agent that reaches the device; empty when none does.</summary>
    public string AgentName { get; init; } = string.Empty;
}
