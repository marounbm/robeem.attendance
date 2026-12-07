namespace robeem.Agent.Drivers;

/// <summary>
/// The code that speaks one kind of machine's own protocol. A new kind of machine is a new driver, registered under the key
/// the server names in its configuration (the connector's key without <c>-agent</c>), and nothing else in the agent changes.
/// </summary>
public interface IDeviceDriver
{
    /// <summary>
    /// Connects to the machine, reads every punch it holds and disconnects. A machine that holds its log must never be changed:
    /// a driver reads, and does not clear.
    /// </summary>
    /// <exception cref="DeviceReadException">The machine could not be reached or read.</exception>
    Task<DeviceReading> ReadAsync(DeviceTarget target, CancellationToken cancellationToken);
}
