namespace robeem.Agent.Drivers;

/// <summary>The drivers this agent has, by key.</summary>
public sealed class DeviceDriverFactory
{
    private readonly Dictionary<string, IDeviceDriver> _drivers;

    public DeviceDriverFactory(IEnumerable<KeyValuePair<string, IDeviceDriver>> drivers)
    {
        _drivers = new Dictionary<string, IDeviceDriver>(drivers, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyCollection<string> Keys => _drivers.Keys;

    /// <summary>The driver for a key, or null when this agent has none (a newer server than the agent knows).</summary>
    public IDeviceDriver? Find(string driverKey) => _drivers.GetValueOrDefault(driverKey);
}
