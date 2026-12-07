using robeem.Contracts.Attendance.Agent;
using robeem.Web.ApiClients;

namespace robeem.Tests.Web;

/// <summary>An Agents client for tests of screens that only need the list of agents.</summary>
public sealed class FakeAgentsApiClient : IAgentsApiClient
{
    public List<AgentItem> Agents { get; } = [];

    public AgentPackageResult? Package { get; set; }

    public int PackageRequests { get; private set; }

    public Task<IReadOnlyList<AgentItem>> ListAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<AgentItem>>(Agents.ToList());

    public Task<ApiSaveResult> CreateAsync(AgentInput input, CancellationToken cancellationToken)
    {
        Agents.Add(new AgentItem { Id = Agents.Count + 1, Name = input.Name, AgentKey = "key" + (Agents.Count + 1), IsActive = input.IsActive });
        return Task.FromResult(ApiSaveResult.Success(Agents.Count));
    }

    public Task<ApiSaveResult> UpdateAsync(int id, AgentInput input, CancellationToken cancellationToken) =>
        Task.FromResult(Agents.Any(a => a.Id == id) ? ApiSaveResult.Success(id) : ApiSaveResult.Missing());

    public Task<AgentPackageResult?> DownloadPackageAsync(int id, CancellationToken cancellationToken)
    {
        PackageRequests++;
        return Task.FromResult(Package);
    }
}
