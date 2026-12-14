using robeem.Agent.Instances;

namespace robeem.Tests.OfficeAgent;

/// <summary>A service manager that only remembers: nothing here starts a real Windows service.</summary>
public sealed class FakeServiceRegistrar : IServiceRegistrar
{
    private readonly Dictionary<string, Service> _services = new(StringComparer.Ordinal);

    public List<string> Calls { get; } = [];

    /// <summary>Gets the service names whose start fails, as a refused start does on a real computer.</summary>
    public HashSet<string> FailToStart { get; } = [];

    public IReadOnlyDictionary<string, Service> Services => _services;

    public bool Exists(string serviceName) => _services.ContainsKey(serviceName);

    public void Create(string serviceName, string displayName, string description, string exePath, string key)
    {
        Calls.Add($"create {serviceName}");
        _services[serviceName] = new Service(displayName, description, exePath, key, Running: false);
    }

    public void Start(string serviceName)
    {
        Calls.Add($"start {serviceName}");
        if (FailToStart.Contains(serviceName))
        {
            throw new ServiceRegistrarException($"Could not start the service {serviceName}.");
        }

        if (_services.TryGetValue(serviceName, out var service))
        {
            _services[serviceName] = service with { Running = true };
        }
    }

    public void Stop(string serviceName)
    {
        Calls.Add($"stop {serviceName}");
        if (_services.TryGetValue(serviceName, out var service))
        {
            _services[serviceName] = service with { Running = false };
        }
    }

    public void Delete(string serviceName)
    {
        Calls.Add($"delete {serviceName}");
        _services.Remove(serviceName);
    }

    public sealed record Service(string DisplayName, string Description, string ExePath, string Key, bool Running);
}
