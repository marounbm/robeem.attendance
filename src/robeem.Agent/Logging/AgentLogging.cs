using Serilog;
using Serilog.Events;

namespace robeem.Agent.Logging;

/// <summary>Writes what the agent logs to the daily file as well as to the usual places (the console, the Windows event log).</summary>
public static class AgentLogging
{
    public static ILoggingBuilder AddAgentFileLog(this ILoggingBuilder logging, string dataFolder)
    {
        // Information and up, but not the framework's own chatter: every HTTP request the agent makes would otherwise be a line.
        var logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("System.Net.Http", LogEventLevel.Warning)
            .WriteTo.File(
                LogFiles.FilePattern(dataFolder),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: null,
                shared: true,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
        return logging.AddSerilog(logger, dispose: true);
    }
}
