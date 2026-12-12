using robeem.Contracts.Attendance.Agent;

namespace robeem.Web.Models;

public sealed class AgentsIndexViewModel
{
    public IReadOnlyList<AgentItem> Agents { get; init; } = [];

    /// <summary>Gets the platforms an agent can be downloaded for, and which of them this server has published.</summary>
    public IReadOnlyList<AgentPlatformItem> Platforms { get; init; } = [];

    /// <summary>Gets a value indicating whether a sync is waiting for an agent, so the page looks again soon.</summary>
    public bool AnySyncPending => Agents.Any(a => a.SyncPending);
}
