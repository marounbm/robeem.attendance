using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using robeem.Agent.Logging;
using robeem.Agent.Status;

namespace robeem.Tests.OfficeAgent;

/// <summary>
/// The agent's status page links to its log files and shows them as plain text. Only the agent's own log files can be asked for, and a
/// file the agent is writing can be read.
/// </summary>
public sealed class LogEndpointsTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "robeem-agent-logs-" + Guid.NewGuid().ToString("N"));

    public LogEndpointsTests()
    {
        Directory.CreateDirectory(LogFiles.Folder(_data));
    }

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    [Theory]
    [InlineData("agent-20261213.log", true)]
    [InlineData("agent-20261213_001.log", true)]
    [InlineData("../agent-20261213.log", false)]
    [InlineData("..\\agent-20261213.log", false)]
    [InlineData("agent-20261213.log/../secret.txt", false)]
    [InlineData("C:\\agent-20261213.log", false)]
    [InlineData("agent-2026.log", false)]
    [InlineData("agent-20261213.txt", false)]
    [InlineData("agent.json", false)]
    [InlineData("config-cache.json", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyTheAgentsOwnLogFileNames_AreLogFiles(string? name, bool expected) =>
        Assert.Equal(expected, LogEndpoints.IsLogFileName(name));

    [Fact]
    public void TheListIsNewestFirst_AndHoldsNothingButLogFiles()
    {
        var folder = LogFiles.Folder(_data);
        File.WriteAllText(Path.Combine(folder, "agent-20261211.log"), "a");
        File.WriteAllText(Path.Combine(folder, "agent-20261213.log"), "ccc");
        File.WriteAllText(Path.Combine(folder, "agent-20261212.log"), "bb");
        File.WriteAllText(Path.Combine(folder, "agent-notes.log"), "not ours");
        File.WriteAllText(Path.Combine(folder, "readme.txt"), "not ours");

        var files = LogEndpoints.List(folder);

        Assert.Equal(["agent-20261213.log", "agent-20261212.log", "agent-20261211.log"], files.Select(f => f.Name));
        Assert.Equal([3L, 2L, 1L], files.Select(f => f.Bytes));
        Assert.Empty(LogEndpoints.List(Path.Combine(_data, "nowhere")));
    }

    [Fact]
    public void ALogFileOnlyResolvesInsideTheLogFolder()
    {
        var folder = LogFiles.Folder(_data);
        File.WriteAllText(Path.Combine(folder, "agent-20261213.log"), "x");
        File.WriteAllText(Path.Combine(_data, "agent-20261213.log"), "outside");

        Assert.Equal(Path.Combine(folder, "agent-20261213.log"), LogEndpoints.Resolve(folder, "agent-20261213.log"));
        Assert.Null(LogEndpoints.Resolve(folder, "agent-20261212.log"));
        Assert.Null(LogEndpoints.Resolve(folder, "../agent-20261213.log"));
    }

    [Fact]
    public void AFileTheAgentIsWriting_CanBeRead()
    {
        var path = Path.Combine(LogFiles.Folder(_data), "agent-20261213.log");
        using var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        writer.Write(Encoding.UTF8.GetBytes("2026-12-13 14:39:28.000 +02:00 [INF] Started.\r\n"));
        writer.Flush();

        Assert.Contains("[INF] Started.", LogEndpoints.Read(path), StringComparison.Ordinal);
    }

    [Fact]
    public void ABigFile_IsShownFromItsEnd_StartingOnAWholeLine_AndSaysSo()
    {
        var path = Path.Combine(LogFiles.Folder(_data), "agent-20261213.log");
        var line = new string('x', 98) + "\r\n";
        var lines = (LogEndpoints.MaxBytes / line.Length) + 500;
        File.WriteAllText(path, string.Concat(Enumerable.Range(0, lines).Select(i => $"{i:D6}{line}")));

        var text = LogEndpoints.Read(path);

        Assert.StartsWith("[Only the last 1024 KB of this", text, StringComparison.Ordinal);
        var body = text[(text.IndexOf('\n', StringComparison.Ordinal) + 1)..];
        Assert.Matches(@"^\d{6}x{98}\r\n", body);
        Assert.EndsWith($"{lines - 1:D6}{line}", text, StringComparison.Ordinal);
        Assert.True(text.Length < LogEndpoints.MaxBytes + 200);
    }

    [Fact]
    public void TheListPage_LinksEachFile_AndEscapes()
    {
        var html = LogEndpoints.RenderList([new LogEndpoints.LogFileItem("agent-20261213.log", 2048, new DateTime(2026, 12, 13, 14, 39, 28))], "C:\\ProgramData\\robeem <Agent>\\logs");

        Assert.Contains("href=\"/logs/agent-20261213.log\"", html, StringComparison.Ordinal);
        Assert.Contains("2 KB", html, StringComparison.Ordinal);
        Assert.Contains("2026-12-13 14:39:28", html, StringComparison.Ordinal);
        Assert.Contains("robeem &lt;Agent&gt;", html, StringComparison.Ordinal);
        Assert.Contains("There is no log file yet.", LogEndpoints.RenderList([], "x"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheEndpoints_ListTheFiles_ShowOne_AndFindNothingElse()
    {
        File.WriteAllText(Path.Combine(LogFiles.Folder(_data), "agent-20261213.log"), "hello from the log");
        File.WriteAllText(Path.Combine(_data, "config-cache.json"), "{\"secret\":1}");
        await using var app = await StartAsync();
        using var client = app.GetTestClient();

        var list = await client.GetAsync("/logs");
        var file = await client.GetAsync("/logs/agent-20261213.log");
        var missing = await client.GetAsync("/logs/agent-20261201.log");
        var other = await client.GetAsync("/logs/config-cache.json");
        var traversal = await client.GetAsync("/logs/..%2Fconfig-cache.json");

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains("agent-20261213.log", await list.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(("text/plain", "hello from the log"), (file.Content.Headers.ContentType!.MediaType, await file.Content.ReadAsStringAsync()));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, traversal.StatusCode);
    }

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(new LogSettings(_data));
        var app = builder.Build();
        app.MapLogs();
        await app.StartAsync();
        return app;
    }
}
