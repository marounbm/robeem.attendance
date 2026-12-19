namespace robeem.Application.Attendance;

/// <summary>
/// Finds the sign-ins to network shares that go into an agent's configuration. A folder device whose address is a UNC path
/// (<c>\server\share\folder</c>) is signed in to with the secret its connection names (<c>AttendanceConnection.SecretRef</c>, a JSON secret
/// <c>{"userName": "...", "password": "..."}</c> in <see cref="Security.ISecretStore"/>). A folder with no secret reference is opened as the
/// agent's service is.
/// </summary>
public interface IAgentShareCredentialResolver
{
    Task<AgentShareResolution> ResolveAsync(string agentKey, CancellationToken cancellationToken);
}
