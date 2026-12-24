namespace robeem.Agent.Storage;

/// <summary>What the agent knows about one machine. Kept on disk, so a restart forgets nothing.</summary>
public sealed class DeviceState
{
    public int DeviceId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string ExternalDeviceId { get; set; } = string.Empty;

    public string Host { get; set; } = string.Empty;

    /// <summary>Gets or sets <c>Unknown</c>, <c>Connected</c> or <c>Unreachable</c>.</summary>
    public string ConnectionState { get; set; } = "Unknown";

    /// <summary>Gets or sets the code reported to the server when the machine could not be read; empty while it can be.</summary>
    public string ErrorCode { get; set; } = string.Empty;

    /// <summary>Gets or sets the words for this computer's own status page.</summary>
    public string ErrorMessage { get; set; } = string.Empty;

    public string Firmware { get; set; } = string.Empty;

    public DateTimeOffset? LastContactAt { get; set; }

    /// <summary>Gets or sets when punches were last taken from the machine.</summary>
    public DateTimeOffset? LastExtractionAt { get; set; }

    /// <summary>Gets or sets how many punches that extraction took.</summary>
    public int LastExtractionCount { get; set; }

    /// <summary>Gets or sets how many punches have been taken from the machine in all.</summary>
    public long TotalExtracted { get; set; }

    /// <summary>Gets or sets how many of them the server has confirmed.</summary>
    public long TotalDelivered { get; set; }

    /// <summary>
    /// Gets or sets the time of the newest punch taken, on the machine's clock. Only an agent that decided by it sets it; since the punches are
    /// remembered one by one (<see cref="PunchMemory"/>) it is read once, to start that memory from what such an agent had taken, then cleared.
    /// </summary>
    public DateTime? HighWater { get; set; }

    /// <summary>Gets or sets the punches an earlier agent had taken within a day of <see cref="HighWater"/>, by id. Read once at the upgrade, then cleared.</summary>
    public Dictionary<string, DateTime> Sent { get; set; } = [];
}
