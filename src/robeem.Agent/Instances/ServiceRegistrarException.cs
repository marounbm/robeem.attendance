namespace robeem.Agent.Instances;

/// <summary>The service manager refused an operation. The message holds what it said, never a configuration.</summary>
public sealed class ServiceRegistrarException : Exception
{
    public ServiceRegistrarException(string message)
        : base(message)
    {
    }
}
