using robeem.Contracts.Attendance.Agent;

namespace robeem.Web.ApiClients;

/// <summary>robeem.Api's office agents (<c>api/attendance/agents</c>).</summary>
public interface IAgentsApiClient
{
    Task<IReadOnlyList<AgentItem>> ListAsync(CancellationToken cancellationToken);

    Task<ApiSaveResult> CreateAsync(AgentInput input, CancellationToken cancellationToken);

    Task<ApiSaveResult> UpdateAsync(int id, AgentInput input, CancellationToken cancellationToken);

    /// <summary>The platforms an agent can be made for, and which of them the server has published.</summary>
    Task<IReadOnlyList<AgentPlatformItem>> ListPlatformsAsync(CancellationToken cancellationToken);

    /// <summary>Makes the agent's package for <paramref name="platform"/>, which gives it a new token: the one before stops working. Null when there is no such agent.</summary>
    Task<AgentPackageResult?> DownloadPackageAsync(int id, string platform, CancellationToken cancellationToken);

    /// <summary>
    /// Makes the agent's configuration file alone (<c>agent.bin</c>) for an agent that is installed already, with the current share sign-ins and
    /// a new token: the one before stops working. Null when there is no such agent.
    /// </summary>
    Task<AgentPackageResult?> DownloadConfigurationAsync(int id, CancellationToken cancellationToken);

    /// <summary>Deletes an agent that nothing uses; the server refuses, with the reason, one that is online or that a connection names.</summary>
    Task<AgentDeleteResult> DeleteAsync(int id, CancellationToken cancellationToken);
}
