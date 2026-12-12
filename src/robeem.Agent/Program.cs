using System.Net;
using robeem.Agent;
using robeem.Agent.Logging;
using robeem.Agent.Status;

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
var dataFolder = options.ResolveDataFolder();
if (options.Validate() is { Count: > 0 } problems)
{
    foreach (var problem in problems)
    {
        Console.Error.WriteLine(problem);
    }

    // A service has no console: the log is where this is read.
    LogFiles.WriteStartupProblem(dataFolder, DateTimeOffset.Now, problems);
    Console.Error.WriteLine("Is agent.json next to the program? It comes in the package downloaded from the Agents screen of robeem.");
    return 1;
}

// The status page is for the person at this computer: loopback only.
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, options.StatusPort));

builder.Logging.AddAgentFileLog(dataFolder);
builder.Services.AddRobeemAgent(dataFolder);

var app = builder.Build();
app.MapStatus();
await app.RunAsync();
return 0;
