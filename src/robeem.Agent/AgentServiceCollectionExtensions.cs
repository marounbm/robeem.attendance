using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using robeem.Agent.Cloud;
using robeem.Agent.Drivers;
using robeem.Agent.Drivers.ZkTeco;
using robeem.Agent.Logging;
using robeem.Agent.Storage;
using robeem.Agent.Sync;

namespace robeem.Agent;

/// <summary>Everything the agent's host runs, in one place so that a test can build the same services the service does.</summary>
public static class AgentServiceCollectionExtensions
{
    public static IServiceCollection AddRobeemAgent(this IServiceCollection services, string dataFolder)
    {
        services.AddSingleton(new AgentStateStore(dataFolder));
        services.AddSingleton(new PunchMemoryStore(dataFolder));
        services.AddSingleton(new Outbox(dataFolder));
        services.AddSingleton(new AgentRuntime(dataFolder));
        services.AddSingleton<OutboxSignal>();

        // The generic host does not provide a clock; the folder watcher asks for one.
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(new DeviceDriverFactory([new KeyValuePair<string, IDeviceDriver>(ZkTecoDriver.Key, new ZkTecoDriver())]));
        services.AddHttpClient<CloudClient>((provider, http) =>
        {
            var agent = provider.GetRequiredService<IOptions<AgentOptions>>().Value;
            http.BaseAddress = new Uri(agent.BaseUrl.TrimEnd('/') + "/");
            http.Timeout = TimeSpan.FromMinutes(2); // a 10 MB export over a slow line
        });
        services.AddSingleton(new LogSettings(dataFolder));
        services.AddHostedService<LogRetentionWorker>();
        services.AddSingleton<HeartbeatSignal>();

        // The pollers are also what a Sync now runs, so the host and the coordinator must share one of each.
        // The share sign-ins come from the sealed configuration (Program.cs registers them); a host without any signs in to nothing.
        services.TryAddSingleton(ShareCredentialSet.Empty);
        services.AddSingleton<IShareConnector, WindowsShareConnector>();
        services.AddSingleton<FolderShareAccess>();
        services.AddSingleton<DevicePoller>();
        services.AddSingleton<FolderPoller>();
        services.AddSingleton<SyncNowCoordinator>();

        // The status page's Connect now makes the heartbeat's very call, so it is shared like the pollers.
        services.AddSingleton<HeartbeatWorker>();
        services.AddHostedService(provider => provider.GetRequiredService<HeartbeatWorker>());
        services.AddHostedService(provider => provider.GetRequiredService<DevicePoller>());
        services.AddHostedService(provider => provider.GetRequiredService<FolderPoller>());
        services.AddHostedService<OutboxSender>();
        return services;
    }
}
