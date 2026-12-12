using robeem.Contracts.Attendance.Agent;

namespace robeem.Application.Attendance;

/// <summary>
/// What an office agent may ask of the server. The agent is not a person: it proves itself by its token alone, and it can see and
/// change only its own devices (the ones its connections name).
/// </summary>
public interface IAgentGateway
{
    /// <summary>The agent the token belongs to, or null when the token is unknown, wrong, or its agent is switched off. All three look the same to the caller.</summary>
    Task<AgentIdentity?> AuthenticateAsync(string? token, CancellationToken cancellationToken);

    Task<AgentConfigResponse> GetConfigAsync(AgentIdentity agent, string? remoteAddress, CancellationToken cancellationToken);

    Task RecordHeartbeatAsync(AgentIdentity agent, AgentHeartbeatRequest request, string? remoteAddress, CancellationToken cancellationToken);

    Task<AgentPunchReceipt> ReceivePunchesAsync(AgentIdentity agent, AgentPunchBatch batch, string? remoteAddress, CancellationToken cancellationToken);

    /// <summary>
    /// An exported file the agent found in the folder of one of its folder devices, read from <paramref name="filePath"/>. It is stored whole
    /// like an uploaded file and read by the connector's payload format; the agent keeps its copy until this answers.
    /// </summary>
    Task<AgentFileReceipt> ReceiveFileAsync(AgentIdentity agent, int deviceId, string fileName, string filePath, string? remoteAddress, CancellationToken cancellationToken);
}
