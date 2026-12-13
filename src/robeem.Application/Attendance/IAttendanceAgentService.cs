using robeem.Application.Common;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Application.Attendance;

/// <summary>The tenant's office agents, as an administrator manages them.</summary>
public interface IAttendanceAgentService
{
    Task<IReadOnlyList<AgentItem>> ListAsync(CancellationToken cancellationToken);

    Task<AgentItem?> GetAsync(int id, CancellationToken cancellationToken);

    /// <summary>Makes an agent with a key of its own and no token yet.</summary>
    Task<SaveResult> CreateAsync(AgentInput input, CancellationToken cancellationToken);

    /// <summary>Renames an agent or switches it on or off. A switched-off agent is refused at once, whatever token it holds.</summary>
    Task<SaveResult> UpdateAsync(int id, AgentInput input, CancellationToken cancellationToken);

    /// <summary>
    /// Gives the agent a new token and stores only its hash. The old token stops working. The token is returned this once, to be put in the
    /// package; null when there is no such agent.
    /// </summary>
    Task<AgentCredentials?> IssueTokenAsync(int id, CancellationToken cancellationToken);

    /// <summary>
    /// Asks the agent to read its machines and folders and send what it finds now, instead of at its next round. The agent only calls out,
    /// so it learns of the request with its next call to the server (within a heartbeat). Refused when the agent is switched off or not
    /// online, or when an earlier request has not been reported done.
    /// </summary>
    Task<AgentSyncRequestResult> RequestSyncAsync(int id, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes an agent that nothing uses: no connection of any integration names it (switched off or not) and it is not online. Anything
    /// else is refused with the reason, and nothing is changed. The audit log keeps that it was deleted.
    /// </summary>
    Task<AgentDeleteResult> DeleteAsync(int id, CancellationToken cancellationToken);
}

/// <summary>What a downloaded package is preconfigured with.</summary>
public sealed record AgentCredentials(int AgentId, string Name, string AgentKey, string Token);
