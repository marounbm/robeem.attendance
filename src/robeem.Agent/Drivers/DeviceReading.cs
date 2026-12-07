namespace robeem.Agent.Drivers;

/// <summary>What one read of a machine found.</summary>
public sealed record DeviceReading(string Firmware, IReadOnlyList<DevicePunch> Punches);
