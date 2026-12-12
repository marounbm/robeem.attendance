using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using robeem.Agent;
using robeem.Agent.Sync;

namespace robeem.Tests.OfficeAgent;

/// <summary>
/// The agent's host must be able to build every service it runs. A worker that asks for something the generic host does not provide
/// (a clock, once) stops the service at start, and nothing but its unanswered status page says so.
/// </summary>
public sealed class AgentHostTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "robeem-agent-host-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    [Fact]
    public void EveryWorkerOfTheAgent_CanBeBuiltByTheHost()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.Configure<AgentOptions>(o => (o.BaseUrl, o.TenantId, o.Token) = ("https://example.test", "demo", "rbm_x_y"));
        builder.Services.AddRobeemAgent(_data);

        using var app = builder.Build();

        // Building each one is the test: the web host adds a service of its own, which is not the agent's.
        var workers = app.Services.GetServices<IHostedService>().Select(w => w.GetType()).Where(t => t.Namespace?.StartsWith("robeem.Agent", StringComparison.Ordinal) == true).Select(t => t.Name).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["DevicePoller", "FolderPoller", "HeartbeatWorker", "LogRetentionWorker", "OutboxSender"], workers);
        Assert.NotNull(app.Services.GetService<TimeProvider>());

        // A Sync now runs the very pollers the host runs, not copies of them.
        Assert.NotNull(app.Services.GetRequiredService<SyncNowCoordinator>());
        Assert.Same(app.Services.GetRequiredService<DevicePoller>(), app.Services.GetServices<IHostedService>().OfType<DevicePoller>().Single());
        Assert.Same(app.Services.GetRequiredService<FolderPoller>(), app.Services.GetServices<IHostedService>().OfType<FolderPoller>().Single());
        Assert.NotNull(app.Services.GetRequiredService<IOptions<AgentOptions>>().Value);
    }
}
