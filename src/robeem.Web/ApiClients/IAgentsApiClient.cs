using robeem.Contracts.Attendance.Agent;

namespace robeem.Web.ApiClients;

/// <summary>robeem.Api's office agents (<c>api/attendance/agents</c>).</summary>
public interface IAgentsApiClient
{
    Task<IReadOnlyList<AgentItem>> ListAsync(CancellationToken cancellationToken);

    Task<ApiSaveResult> CreateAsync(AgentInput input, CancellationToken cancellationToken);

    Task<ApiSaveResult> UpdateAsync(int id, AgentInput input, CancellationToken cancellationToken);

    /// <summary>Makes the agent's package, which gives it a new token: the one before stops working. Null when there is no such agent.</summary>
    Task<AgentPackageResult?> DownloadPackageAsync(int id, CancellationToken cancellationToken);
}
