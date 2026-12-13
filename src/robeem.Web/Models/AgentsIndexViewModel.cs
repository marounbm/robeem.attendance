using robeem.Contracts.Attendance.Agent;

namespace robeem.Web.Models;

public sealed class AgentsIndexViewModel
{
    public IReadOnlyList<AgentItem> Agents { get; init; } = [];

    /// <summary>Gets the platforms an agent can be downloaded for, and which of them this server has published.</summary>
    public IReadOnlyList<AgentPlatformItem> Platforms { get; init; } = [];
}
