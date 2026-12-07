using robeem.Contracts.Attendance.Agent;

namespace robeem.Web.Models;

public sealed class AgentsIndexViewModel
{
    public IReadOnlyList<AgentItem> Agents { get; init; } = [];
}
