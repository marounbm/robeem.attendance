using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using robeem.Agent.Logging;

namespace robeem.Tests.OfficeAgent;

/// <summary>The agent's log: one file a day in the logs folder of its data folder, and only the last ten days are kept.</summary>
public sealed class AgentLogFileTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 12);

    private readonly string _data = Path.Combine(Path.GetTempPath(), "robeem-agent-log-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    [Fact]
    public void ALoggedLine_GoesToTheFileOfTheDay_InTheLogsFolder_WithAnISODate()
    {
        using (var services = new ServiceCollection().AddLogging(l => l.AddAgentFileLog(_data)).BuildServiceProvider())
        {
            services.GetRequiredService<ILoggerFactory>().CreateLogger("Probe").LogWarning("Something to read later {Count}.", 3);
        }

        var file = Assert.Single(Directory.GetFiles(Path.Combine(_data, "logs")));
        Assert.Matches(@"^agent-\d{8}\.log$", Path.GetFileName(file));
        Assert.Equal(DateOnly.FromDateTime(DateTime.Now), LogFiles.DayOf(Path.GetFileName(file)));
        var text = File.ReadAllText(file);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2} \[WRN\] Probe: Something to read later 3\.", text);
    }

    [Fact]
    public void TheFrameworksChatter_IsNotLogged_ButTheAgentsOwnInformationIs()
    {
        using (var services = new ServiceCollection().AddLogging(l => l.AddAgentFileLog(_data)).BuildServiceProvider())
        {
            var factory = services.GetRequiredService<ILoggerFactory>();
            factory.CreateLogger("Microsoft.Hosting.Lifetime").LogInformation("Now listening on a port.");
            factory.CreateLogger("System.Net.Http.HttpClient.CloudClient.ClientHandler").LogInformation("Sending HTTP request.");
            factory.CreateLogger("robeem.Agent.Sync.FolderPoller").LogInformation("Sent export.csv.");
        }

        var text = File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(_data, "logs"))));
        Assert.Contains("Sent export.csv.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Now listening", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Sending HTTP request", text, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTheLastTenDaysAreKept_ByTheDateInTheName_AndOtherFilesAreLeftAlone()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_data, "logs")).FullName;
        foreach (var daysAgo in new[] { 0, 1, 9, 10, 11, 40 })
        {
            Touch(Path.Combine(folder, $"agent-{Today.AddDays(-daysAgo).ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log"));
        }

        Touch(Path.Combine(folder, $"agent-{Today.AddDays(-12).ToString("yyyyMMdd", CultureInfo.InvariantCulture)}_001.log"));
        Touch(Path.Combine(folder, "notes.txt"));
        Touch(Path.Combine(folder, "agent-latest.log"));

        var deleted = LogFiles.Purge(_data, Today);

        Assert.Equal(4, deleted);
        var left = Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(
            [
                "agent-20261203.log",
                "agent-20261211.log",
                "agent-20261212.log",
                "agent-latest.log",
                "notes.txt",
            ],
            left);
        Assert.Equal(0, LogFiles.Purge(_data, Today));
    }

    [Fact]
    public void AnOldFileIsDeletedEvenWhenNothingWasLoggedOnTheDaysBetween()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_data, "logs")).FullName;
        Touch(Path.Combine(folder, "agent-20261101.log"));
        Touch(Path.Combine(folder, "agent-20261212.log"));

        Assert.Equal(1, LogFiles.Purge(_data, Today));
        Assert.Equal(["agent-20261212.log"], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    [Fact]
    public void WithNoLogsFolderYet_ThereIsNothingToPurge()
    {
        Assert.Equal(0, LogFiles.Purge(_data, Today));
        Assert.False(Directory.Exists(Path.Combine(_data, "logs")));
    }

    [Fact]
    public void AConfigurationThatCannotBeUsed_IsWrittenToTheLog_BecauseAServiceHasNoConsole()
    {
        LogFiles.WriteStartupProblem(_data, new DateTimeOffset(2026, 12, 12, 9, 30, 0, TimeSpan.FromHours(2)), ["Agent:Token is missing.", "Agent:TenantId is missing."]);

        var lines = File.ReadAllLines(Path.Combine(_data, "logs", "agent-20261212.log"));
        Assert.Equal(
            [
                "2026-12-12 09:30:00.000 +02:00 [ERR] The agent did not start: Agent:Token is missing.",
                "2026-12-12 09:30:00.000 +02:00 [ERR] The agent did not start: Agent:TenantId is missing.",
            ],
            lines);
    }

    [Fact]
    public void ThePurgeWorker_UsesTheClockAndTheAgentsDataFolder()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_data, "logs")).FullName;
        Touch(Path.Combine(folder, "agent-20261201.log"));
        Touch(Path.Combine(folder, "agent-20261210.log"));
        var worker = new LogRetentionWorker(new LogSettings(_data), new FixedTimeProvider(new DateTime(2026, 12, 12, 8, 0, 0)), Microsoft.Extensions.Logging.Abstractions.NullLogger<LogRetentionWorker>.Instance);

        Assert.Equal(1, worker.PurgeNow());
        Assert.Equal(["agent-20261210.log"], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    private static void Touch(string path) => File.WriteAllText(path, "x");
}
