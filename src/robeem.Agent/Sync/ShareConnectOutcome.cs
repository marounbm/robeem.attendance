namespace robeem.Agent.Sync;

/// <summary>How a sign-in to a share went.</summary>
public enum ShareConnectOutcome
{
    Connected,
    AccessDenied,
    NotFound,
    Unsupported,
    Failed,
}
