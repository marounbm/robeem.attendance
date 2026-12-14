using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using robeem.Agent;
using robeem.Agent.Status;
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
    public async Task ConnectNow_CallsTheServerAtOnce_AndTheStatusPageAnswersWhyItCouldNotConnect()
    {
        // Nothing listens on port 1, so the call fails at once and the same way everywhere.
        await using var app = await StartStatusPageAsync("http://127.0.0.1:1");
        using var client = app.GetTestClient();

        var pressed = await client.PostAsync("/connect-now", content: null);
        var page = await client.GetStringAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, pressed.StatusCode);
        Assert.Equal("/", pressed.Headers.Location?.OriginalString);
        Assert.Contains("<span class=\"bad\">Could not connect</span> to http://127.0.0.1:1", page, StringComparison.Ordinal);
        Assert.Contains("The server could not be reached.", page, StringComparison.Ordinal);
        Assert.DoesNotContain("rbm_x_y", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConnectNowAndSyncNow_AreRefusedFromAnotherSiteOrAnotherName()
    {
        await using var app = await StartStatusPageAsync("http://127.0.0.1:1");
        using var client = app.GetTestClient();

        foreach (var path in new[] { "/connect-now", "/sync-now" })
        {
            using var otherSite = new HttpRequestMessage(HttpMethod.Post, path);
            otherSite.Headers.Add("Origin", "https://evil.example");
            using var otherName = new HttpRequestMessage(HttpMethod.Post, path);
            otherName.Headers.Host = "evil.example";

            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(otherSite)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(otherName)).StatusCode);
        }

        Assert.DoesNotContain("Connection test", await client.GetStringAsync("/"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheStatusPage_NamesItsInstanceItsKeyAndItsPort_AndTheDefaultAgentSaysItIsNotAnInstance()
    {
        await using var instance = await StartStatusPageAsync("http://127.0.0.1:1", o => (o.Instance, o.AgentKey, o.StatusPort, o.Name) = ("bbb222", "bbb222", 5200, "Floor 2"));
        using var client = instance.GetTestClient();

        var page = await client.GetStringAsync("/");
        var json = JsonNode.Parse(await client.GetStringAsync("/status.json"))!;

        Assert.Contains("Floor 2 &middot; additional agent bbb222 &middot; status page port 5200", page, StringComparison.Ordinal);
        Assert.Equal("bbb222", (string?)json["instance"]);
        Assert.Equal("bbb222", (string?)json["agentKey"]);
        Assert.Equal(5200, (int?)json["statusPort"]);
        Assert.DoesNotContain("rbm_x_y", page, StringComparison.Ordinal);

        await using var main = await StartStatusPageAsync("http://127.0.0.1:1", o => (o.AgentKey, o.StatusPort, o.Name) = ("aaa111", 5199, "Main"));
        using var mainClient = main.GetTestClient();
        var mainPage = await mainClient.GetStringAsync("/");

        Assert.Contains("Main &middot; agent aaa111 &middot; status page port 5199", mainPage, StringComparison.Ordinal);
        Assert.Equal(string.Empty, (string?)JsonNode.Parse(await mainClient.GetStringAsync("/status.json"))!["instance"]);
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

        // Connect now makes the heartbeat's very call: the worker the host runs is the one the status page uses.
        Assert.Same(app.Services.GetRequiredService<HeartbeatWorker>(), app.Services.GetServices<IHostedService>().OfType<HeartbeatWorker>().Single());
    }

    private async Task<WebApplication> StartStatusPageAsync(string serverUrl, Action<AgentOptions>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.Configure<AgentOptions>(o =>
        {
            (o.BaseUrl, o.TenantId, o.Token, o.DataFolder) = (serverUrl, "demo", "rbm_x_y", _data);
            configure?.Invoke(o);
        });
        builder.Services.AddRobeemAgent(_data);
        var app = builder.Build();
        app.MapStatus();
        await app.StartAsync();
        return app;
    }
}
