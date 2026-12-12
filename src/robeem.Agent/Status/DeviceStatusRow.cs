namespace robeem.Agent.Status;

/// <summary>One machine on the status page.</summary>
public sealed class DeviceStatusRow
{
    /// <summary>Gets the server's id of the device, which the waiting punches of one machine are asked for by.</summary>
    public int DeviceId { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Address { get; init; } = string.Empty;

    /// <summary><c>Unknown</c>, <c>Connected</c> or <c>Unreachable</c>.</summary>
    public string Connection { get; init; } = "Unknown";

    public string Problem { get; init; } = string.Empty;

    public string Firmware { get; init; } = string.Empty;

    public DateTimeOffset? LastContactAt { get; init; }

    public DateTimeOffset? LastExtractionAt { get; init; }

    /// <summary>Gets when the agent will next read this machine or folder.</summary>
    public DateTimeOffset? NextExtractionAt { get; init; }

    public int LastExtractionCount { get; init; }

    public long TotalExtracted { get; init; }

    public long TotalDelivered { get; init; }

    public int Waiting { get; init; }

    /// <summary>Gets a value indicating whether this is a watched folder of exported files, not a machine: its address is the folder's path.</summary>
    public bool IsFolder { get; init; }

    /// <summary>Gets how many files wait in the folder to be sent, for a folder.</summary>
    public int WaitingFiles { get; init; }
}
