using robeem.Contracts.Attendance.Agent;
using robeem.Web.ApiClients;

namespace robeem.Tests.Web;

/// <summary>An Agents client for tests of screens that only need the list of agents.</summary>
public sealed class FakeAgentsApiClient : IAgentsApiClient
{
    public List<AgentItem> Agents { get; } = [];

    public AgentPackageResult? Package { get; set; }

    public int PackageRequests { get; private set; }

    public List<AgentPlatformItem> Platforms { get; } =
    [
        new() { Key = "win-x64", DisplayName = "Windows 64-bit", Kind = "Msi", Available = true },
        new() { Key = "linux-x64", DisplayName = "Linux 64-bit (x64)", Kind = "TarGz", Available = false },
    ];

    /// <summary>Gets the platform of the last package asked for.</summary>
    public string? LastPlatform { get; private set; }

    public AgentDeleteResult DeleteResult { get; set; } = new(true, null);

    public List<int> DeleteRequests { get; } = [];

    public AgentPackageResult? Configuration { get; set; }

    public List<int> ConfigurationRequests { get; } = [];

    public Task<IReadOnlyList<AgentItem>> ListAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<AgentItem>>(Agents.ToList());

    public Task<ApiSaveResult> CreateAsync(AgentInput input, CancellationToken cancellationToken)
    {
        Agents.Add(new AgentItem { Id = Agents.Count + 1, Name = input.Name, AgentKey = "key" + (Agents.Count + 1), IsActive = input.IsActive });
        return Task.FromResult(ApiSaveResult.Success(Agents.Count));
    }

    public Task<ApiSaveResult> UpdateAsync(int id, AgentInput input, CancellationToken cancellationToken) =>
        Task.FromResult(Agents.Any(a => a.Id == id) ? ApiSaveResult.Success(id) : ApiSaveResult.Missing());

    public Task<IReadOnlyList<AgentPlatformItem>> ListPlatformsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AgentPlatformItem>>(Platforms.ToList());

    public Task<AgentDeleteResult> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        DeleteRequests.Add(id);
        return Task.FromResult(DeleteResult);
    }

    public Task<AgentPackageResult?> DownloadPackageAsync(int id, string platform, CancellationToken cancellationToken)
    {
        PackageRequests++;
        LastPlatform = platform;
        return Task.FromResult(Package);
    }

    public Task<AgentPackageResult?> DownloadConfigurationAsync(int id, CancellationToken cancellationToken)
    {
        ConfigurationRequests.Add(id);
        return Task.FromResult(Configuration);
    }
}
