namespace robeem.Agent.Sync;

/// <summary>Signs the agent's service in to a network share (<c>\\server\share</c>) with the credentials of one folder.</summary>
public interface IShareConnector
{
    ShareConnectResult Connect(string shareRoot, ShareCredentials credentials);

    /// <summary>Ends a sign-in made by <see cref="Connect"/>. Never throws.</summary>
    void Disconnect(string shareRoot);
}
