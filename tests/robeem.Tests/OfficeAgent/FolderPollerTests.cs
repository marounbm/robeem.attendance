using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Web;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using robeem.Agent;
using robeem.Agent.Cloud;
using robeem.Agent.Storage;
using robeem.Agent.Sync;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Tests.OfficeAgent;

/// <summary>
/// A folder of exported files the agent watches: each file is sent whole, and only once the server has confirmed it is it zipped into
/// <c>processed</c> and removed. Until then it stays where it is, so an outage costs nothing.
/// </summary>
public sealed class FolderPollerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "robeem-folder-" + Guid.NewGuid().ToString("N"));
    private readonly string _watched;
    private readonly string _data;
    private readonly FakeServer _server = new();
    private readonly AgentStateStore _state;
    private readonly AgentRuntime _runtime;
    private readonly AgentOptions _options = new() { BaseUrl = "https://example.test", TenantId = "demo", Token = "rbm_x_y", AgentKey = "x", FolderSettleSeconds = 0 };

    public FolderPollerTests()
    {
        _watched = Path.Combine(_root, "exports");
        _data = Path.Combine(_root, "data");
        Directory.CreateDirectory(_watched);
        _state = new AgentStateStore(_data);
        _runtime = new AgentRuntime(_data);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task AFile_IsSentWhole_ThenZippedIntoProcessed_AndNoLongerWaits()
    {
        var file = Write("export.csv", "id,time\r\n1,08:00\r\n");

        await ScanAsync();

        var sent = Assert.Single(_server.Files);
        Assert.Equal((7, "export.csv", "id,time\r\n1,08:00\r\n"), (sent.DeviceId, sent.Name, sent.Content));
        Assert.Equal("Bearer rbm_x_y", sent.Authorization);
        Assert.False(File.Exists(file));

        var zipPath = Assert.Single(Directory.GetFiles(Path.Combine(_watched, "processed")));
        Assert.StartsWith("export_", Path.GetFileName(zipPath), StringComparison.Ordinal);
        using var zip = ZipFile.OpenRead(zipPath);
        var entry = Assert.Single(zip.Entries);
        using var reader = new StreamReader(entry.Open());
        Assert.Equal(("export.csv", "id,time\r\n1,08:00\r\n"), (entry.Name, reader.ReadToEnd()));

        var state = _state.Get(7);
        Assert.Equal(("Connected", 5, 5L, 5L), (state.ConnectionState, state.LastExtractionCount, state.TotalExtracted, state.TotalDelivered));
        Assert.NotNull(state.LastExtractionAt);
        Assert.Equal(0, FolderFiles.CountWaiting(_watched));
    }

    [Fact]
    public async Task WhileTheServerIsOutOfReach_TheFileStaysWhereItIs_AndGoesOnceTheServerIsBack()
    {
        var file = Write("export.csv", "data");
        _server.Down = true;

        await ScanAsync();

        Assert.True(File.Exists(file));
        Assert.False(Directory.Exists(Path.Combine(_watched, "processed")));
        Assert.False(_runtime.ServerReachable);
        Assert.Equal(1, FolderFiles.CountWaiting(_watched));

        _server.Down = false;
        await ScanAsync();

        Assert.False(File.Exists(file));
        Assert.Single(Directory.GetFiles(Path.Combine(_watched, "processed")));
        Assert.Single(_server.Files);
    }

    [Fact]
    public async Task AFileTheServerWillNotTake_IsMovedToRejectedWithTheReason_AndIsNotSentAgain()
    {
        _server.Refusal = "The file has no timestamp column.";
        var file = Write("odd.csv", "data");

        await ScanAsync();
        await ScanAsync();

        Assert.False(File.Exists(file));
        var rejected = Directory.GetFiles(Path.Combine(_watched, "rejected"));
        Assert.Equal(2, rejected.Length);
        var reason = rejected.Single(p => p.EndsWith(".reason.txt", StringComparison.Ordinal));
        Assert.Equal("The file has no timestamp column.", File.ReadAllText(reason));
        Assert.Single(_server.Files);
        Assert.False(Directory.Exists(Path.Combine(_watched, "processed")));
    }

    [Fact]
    public async Task AnEmptyFile_IsSetAsideWithoutAskingTheServer()
    {
        Write("empty.csv", string.Empty);

        await ScanAsync();

        Assert.Empty(_server.Files);
        Assert.Contains(Directory.GetFiles(Path.Combine(_watched, "rejected")), p => p.EndsWith(".reason.txt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OnlyExportsAreSent_NotSubfoldersTemporaryHiddenOrFreshFiles()
    {
        Directory.CreateDirectory(Path.Combine(_watched, "old"));
        File.WriteAllText(Path.Combine(_watched, "old", "inside.csv"), "x");
        Write("~$export.xlsx", "x");
        Write("download.crdownload", "x");
        Write(".hidden", "x");
        var hidden = Write("secret.csv", "x");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        Write("real.csv", "x");

        await ScanAsync();

        Assert.Equal(["real.csv"], _server.Files.Select(f => f.Name));
        Assert.True(File.Exists(Path.Combine(_watched, "old", "inside.csv")));
        Assert.True(File.Exists(hidden));

        // A file still being written (touched a moment ago) waits for the next round.
        _options.FolderSettleSeconds = 3600;
        Write("fresh.csv", "x");
        await ScanAsync();
        Assert.Single(_server.Files);
    }

    [Fact]
    public async Task ASecondFileWithTheSameName_GetsItsOwnZip()
    {
        Write("export.csv", "one");
        await ScanAsync();
        Write("export.csv", "two");
        await ScanAsync();

        Assert.Equal(2, Directory.GetFiles(Path.Combine(_watched, "processed")).Length);
        Assert.Equal(["one", "two"], _server.Files.Select(f => f.Content));
    }

    [Fact]
    public async Task AFolderThatIsNotThere_IsUnreachableWithAFixedCode_AndIsReadAgainWhenItAppears()
    {
        var missing = Assignment(Path.Combine(_root, "nowhere"));

        await Poller().ScanAsync(missing, CancellationToken.None);

        var state = _state.Get(7);
        Assert.Equal((AgentProtocol.Unreachable, "FolderNotFound"), (state.ConnectionState, state.ErrorCode));
        Assert.Contains("FolderNotFound", AgentProtocol.ErrorCodes);

        Directory.CreateDirectory(missing.Host);
        await Poller().ScanAsync(missing, CancellationToken.None);
        Assert.Equal(("Connected", string.Empty), (_state.Get(7).ConnectionState, _state.Get(7).ErrorCode));
    }

    [Fact]
    public async Task AFileThatWasSentButCannotBeZipped_IsNotSentASecondTime()
    {
        var file = Write("export.csv", "data");

        // A processed folder that cannot be made: a file stands where the folder should be.
        var blocker = Path.Combine(_watched, "processed");
        File.WriteAllText(blocker, "in the way");
        File.SetAttributes(blocker, FileAttributes.Hidden);
        var poller = Poller();
        await poller.ScanAsync(Assignment(_watched), CancellationToken.None);
        await poller.ScanAsync(Assignment(_watched), CancellationToken.None);

        Assert.True(File.Exists(file));
        Assert.Single(_server.Files);
    }

    [Theory]
    [InlineData("robeem.attendance.folder", "")]
    [InlineData("robeem.attendance.folder", "\\")]
    [InlineData("robeem.attendance.folder", "/")]
    [InlineData("robeem attendance.folder 2026", "")]
    [InlineData("exports.v2.1", "")]
    public async Task AFolderWhoseNameHasDotsOrSpaces_IsReadLikeAnyOther_AndItsFilesAreZippedBesideIt(string folderName, string trailingSeparator)
    {
        var folder = Path.Combine(_root, folderName);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "attendance.2026.12.13.report.csv");
        File.WriteAllText(file, "id,time\r\n1,08:00\r\n");

        await Poller().ScanAsync(Assignment(folder + trailingSeparator), CancellationToken.None);

        var sent = Assert.Single(_server.Files);
        Assert.Equal("attendance.2026.12.13.report.csv", sent.Name);
        Assert.False(File.Exists(file));
        var zipPath = Assert.Single(Directory.GetFiles(Path.Combine(folder, "processed")));
        Assert.StartsWith("attendance.2026.12.13.report_", Path.GetFileName(zipPath), StringComparison.Ordinal);
        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Equal("attendance.2026.12.13.report.csv", Assert.Single(zip.Entries).Name);
        Assert.Equal(("Connected", string.Empty), (_state.Get(7).ConnectionState, _state.Get(7).ErrorCode));
    }

    private static AgentDeviceAssignment Assignment(string folder) =>
        new() { DeviceId = 7, ExternalDeviceId = "EXPORTS-1", Name = "Exports folder", DriverKey = AgentProtocol.FolderDriver, Host = folder, TimeZoneId = "Asia/Beirut" };

    private string Write(string name, string content)
    {
        var path = Path.Combine(_watched, name);
        File.WriteAllText(path, content);
        return path;
    }

    private Task ScanAsync() => Poller().ScanAsync(Assignment(_watched), CancellationToken.None);

    private FolderPoller Poller(FolderShareAccess? shares = null) => new(
        _runtime,
        _state,
        new CloudClient(new HttpClient(_server) { BaseAddress = new Uri("https://example.test/") }, Options.Create(_options)),
        Options.Create(_options),
        TimeProvider.System,
        NullLogger<FolderPoller>.Instance,
        shares ?? new FolderShareAccess(ShareCredentialSet.Empty, new FakeShareConnector(ShareConnectOutcome.Connected)));

    private sealed class FakeServer : HttpMessageHandler
    {
        public bool Down { get; set; }

        public string? Refusal { get; set; }

        public List<SentFile> Files { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Down)
            {
                throw new HttpRequestException("The server is down.");
            }

            var content = Encoding.UTF8.GetString(await request.Content!.ReadAsByteArrayAsync(cancellationToken));
            var deviceId = int.Parse(request.RequestUri!.Segments[^1], CultureInfo.InvariantCulture);
            var name = HttpUtility.ParseQueryString(request.RequestUri.Query)["name"]!;
            Files.Add(new SentFile(deviceId, name, content, request.Headers.Authorization?.ToString() ?? string.Empty));

            return Refusal is { } reason
                ? new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent($$"""{"title":"The file could not be stored.","detail":"{{reason}}"}""", Encoding.UTF8, "application/problem+json") }
                : new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent("""{"batchId":1,"status":"Succeeded","recordsIngested":5,"recordsFailed":0}""", Encoding.UTF8, "application/json") };
        }
    }

    private sealed record SentFile(int DeviceId, string Name, string Content, string Authorization);
}
