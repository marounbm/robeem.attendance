using System.Net;
using robeem.Agent;
using robeem.Agent.Logging;
using robeem.Agent.Status;

// Run by the installer while it installs: puts the package's agent.bin where the agent reads it, then exits.
if (args is [ConfigImport.Verb, var installerPath])
{
    return ConfigImport.Run(installerPath, AppContext.BaseDirectory, Console.Error);
}

var builder = WebApplication.CreateBuilder(args);

// A Windows service, or a systemd one on Linux. Each does nothing when the agent is not started by its service manager.
builder.Host.UseWindowsService(options => options.ServiceName = "RobeemAgent");
builder.Host.UseSystemd();

// agent.bin is made by the server for this tenant and agent (the package) and sealed; the installer keeps its own sealed copy. An
// agent.json of an earlier package is still read when there is no agent.bin. devices.local.json holds what must never leave this
// computer, such as a machine's communication key: { "Devices": { "<device id>": { "CommKey": 1234 } } }.
var startupProblems = new List<string>();
builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, ConfigImport.LegacyFileName), optional: true, reloadOnChange: false);
var sealedConfig = Path.Combine(AppContext.BaseDirectory, ConfigImport.FileName);
if (File.Exists(sealedConfig))
{
    try
    {
        builder.Configuration.AddJsonStream(new MemoryStream(AgentConfigFile.ReadJson(sealedConfig)));
    }
    catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
    {
        // The message never quotes the file: it holds the token.
        startupProblems.Add($"{ConfigImport.FileName} cannot be opened here: it is not the file this computer's installer made, or it was changed. Install the agent again from a package.");
    }
}

builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "devices.local.json"), optional: true, reloadOnChange: false);

var section = builder.Configuration.GetSection(AgentOptions.SectionName);
builder.Services.Configure<AgentOptions>(section);
var options = section.Get<AgentOptions>() ?? new AgentOptions();
var dataFolder = options.ResolveDataFolder();
startupProblems.AddRange(options.Validate());
if (startupProblems.Count > 0)
{
    foreach (var problem in startupProblems)
    {
        Console.Error.WriteLine(problem);
    }

    // A service has no console: the log is where this is read.
    LogFiles.WriteStartupProblem(dataFolder, DateTimeOffset.Now, startupProblems);
    Console.Error.WriteLine($"Is {ConfigImport.FileName} next to the program? It comes in the package downloaded from the Agents screen of robeem.");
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
