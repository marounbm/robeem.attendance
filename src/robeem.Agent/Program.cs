using System.Net;
using robeem.Agent;
using robeem.Agent.Instances;
using robeem.Agent.Logging;
using robeem.Agent.Status;
using robeem.Agent.Sync;

var command = AgentCommandLine.Parse(args);
switch (command.Kind)
{
    case AgentCommandKind.Invalid:
        Console.Error.WriteLine(command.Problem);
        Console.Error.WriteLine(AgentCommand.Usage);
        return 1;

    // Run by the installer while it installs: puts the package's agent.bin where the agent reads it (or makes another agent of this computer), then exits.
    case AgentCommandKind.ImportConfigBeside:
        return ConfigImport.Run(
            command.Argument!,
            AppContext.BaseDirectory,
            Console.Error,
            instances: OperatingSystem.IsWindows() ? InstanceInstaller.ForThisComputer(AppContext.BaseDirectory) : null);

    case AgentCommandKind.AddInstance or AgentCommandKind.RemoveInstance or AgentCommandKind.ListInstances
        or AgentCommandKind.StopInstances or AgentCommandKind.StartInstances or AgentCommandKind.RemoveInstances:
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("Several agents on one computer are supported on Windows only.");
            return 1;
        }

        return InstanceCommands.Run(command, AppContext.BaseDirectory, InstanceInstaller.ForThisComputer(AppContext.BaseDirectory), Console.Out, Console.Error);
}

var builder = WebApplication.CreateBuilder(args);

// The default agent is the one the installer made: its configuration lies beside the program. An additional instance (--instance <key>) is the
// same program with its own folder for the configuration, the queue and the logs, and its own service.
var instance = command.Instance;
var configFolder = instance is null
    ? AppContext.BaseDirectory
    : AgentInstances.Folder(AgentOptions.DefaultDataFolder(), instance);

// A Windows service, or a systemd one on Linux. Each does nothing when the agent is not started by its service manager.
builder.Host.UseWindowsService(options => options.ServiceName = instance is null ? AgentInstances.DefaultServiceName : AgentInstances.ServiceName(instance));
builder.Host.UseSystemd();

// An instance keeps its data in its own folder unless its configuration says otherwise; the sealed file below can override this.
if (instance is not null)
{
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        [$"{AgentOptions.SectionName}:{nameof(AgentOptions.Instance)}"] = instance,
        [$"{AgentOptions.SectionName}:{nameof(AgentOptions.DataFolder)}"] = configFolder,
    });
}

// agent.bin is made by the server for this tenant and agent (the package) and sealed; the installer keeps its own copy. An
// agent.json of an earlier package is still read when there is no agent.bin. devices.local.json holds a machine's communication key:
// { "Devices": { "<device id>": { "CommKey": 1234 } } }. The sign-ins to network shares are only ever read from agent.bin: the platform
// puts them there, and changing one means downloading a new configuration and replacing the file.
var startupProblems = new List<string>();
var shareCredentials = ShareCredentialSet.Empty;
builder.Configuration.AddJsonFile(Path.Combine(configFolder, ConfigImport.LegacyFileName), optional: true, reloadOnChange: false);
var sealedConfig = Path.Combine(configFolder, ConfigImport.FileName);
if (File.Exists(sealedConfig))
{
    try
    {
        var sealedJson = AgentConfigFile.ReadJson(sealedConfig);
        builder.Configuration.AddJsonStream(new MemoryStream(sealedJson));
        shareCredentials = ShareCredentialSet.FromJson(sealedJson);
    }
    catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
    {
        // The message never quotes the file: it holds the token.
        startupProblems.Add($"{ConfigImport.FileName} cannot be opened here: it is not the file this computer's installer made, or it was changed. Install the agent again from a package.");
    }
}

builder.Configuration.AddJsonFile(Path.Combine(configFolder, "devices.local.json"), optional: true, reloadOnChange: false);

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
    Console.Error.WriteLine($"Is {ConfigImport.FileName} in {configFolder}? It comes in the package downloaded from the Agents screen of robeem.");
    return 1;
}

// The status page is for the person at this computer: loopback only.
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, options.StatusPort));

builder.Logging.AddAgentFileLog(dataFolder);
builder.Services.AddSingleton(shareCredentials);
builder.Services.AddRobeemAgent(dataFolder);

var app = builder.Build();
app.MapStatus();
await app.RunAsync();
return 0;
