namespace robeem.Agent.Status;

/// <summary>One machine on the status page.</summary>
public sealed class DeviceStatusRow
{
    public string Name { get; init; } = string.Empty;

    public string Address { get; init; } = string.Empty;

    /// <summary><c>Unknown</c>, <c>Connected</c> or <c>Unreachable</c>.</summary>
    public string Connection { get; init; } = "Unknown";

    public string Problem { get; init; } = string.Empty;

    public string Firmware { get; init; } = string.Empty;

    public DateTimeOffset? LastContactAt { get; init; }

    public DateTimeOffset? LastExtractionAt { get; init; }

    public int LastExtractionCount { get; init; }

    public long TotalExtracted { get; init; }

    public long TotalDelivered { get; init; }

    public int Waiting { get; init; }
}
