namespace robeem.Agent.Drivers;

/// <summary>Where a machine is and how long to wait for it.</summary>
public sealed record DeviceTarget(string Host, int? Port, int CommKey, TimeSpan Timeout);
