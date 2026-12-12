using System.Net;
using Microsoft.Extensions.Options;
using robeem.Agent;
using robeem.Agent.Cloud;
using robeem.Agent.Drivers;
using robeem.Agent.Drivers.ZkTeco;
using robeem.Agent.Status;
using robeem.Agent.Storage;
using robeem.Agent.Sync;

// Run by the MSI while it installs: puts the package's agent.json where the service reads it, then exits.
if (args is [ConfigImport.Verb, var installerPath])
{
    return ConfigImport.Run(installerPath, AppContext.BaseDirectory, Console.Error);
}

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService(options => options.ServiceName = "RobeemAgent");

// agent.json is made by the server for this tenant and agent (the package); devices.local.json holds what must never leave this
// computer, such as a machine's communication key: { "Devices": { "<device id>": { "CommKey": 1234 } } }.
builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "agent.json"), optional: true, reloadOnChange: false);
builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "devices.local.json"), optional: true, reloadOnChange: false);

var section = builder.Configuration.GetSection(AgentOptions.SectionName);
builder.Services.Configure<AgentOptions>(section);
var options = section.Get<AgentOptions>() ?? new AgentOptions();
if (options.Validate() is { Count: > 0 } problems)
{
    foreach (var problem in problems)
    {
        Console.Error.WriteLine(problem);
    }

    Console.Error.WriteLine("Is agent.json next to the program? It comes in the package downloaded from the Agents screen of robeem.");
    return 1;
}

// The status page is for the person at this computer: loopback only.
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, options.StatusPort));

var dataFolder = options.ResolveDataFolder();
builder.Services.AddSingleton(new AgentStateStore(dataFolder));
builder.Services.AddSingleton(new Outbox(dataFolder));
builder.Services.AddSingleton(new AgentRuntime(dataFolder));
builder.Services.AddSingleton<OutboxSignal>();
builder.Services.AddSingleton(new DeviceDriverFactory([new KeyValuePair<string, IDeviceDriver>(ZkTecoDriver.Key, new ZkTecoDriver())]));
builder.Services.AddHttpClient<CloudClient>((services, http) =>
{
    var agent = services.GetRequiredService<IOptions<AgentOptions>>().Value;
    http.BaseAddress = new Uri(agent.BaseUrl.TrimEnd('/') + "/");
    http.Timeout = TimeSpan.FromMinutes(2); // a 10 MB export over a slow line
});
builder.Services.AddHostedService<HeartbeatWorker>();
builder.Services.AddHostedService<DevicePoller>();
builder.Services.AddHostedService<FolderPoller>();
builder.Services.AddHostedService<OutboxSender>();

var app = builder.Build();
app.MapStatus();
await app.RunAsync();
return 0;
