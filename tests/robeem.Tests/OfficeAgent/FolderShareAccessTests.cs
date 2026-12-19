using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using robeem.Agent;
using robeem.Agent.Cloud;
using robeem.Agent.Storage;
using robeem.Agent.Sync;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Tests.OfficeAgent;

/// <summary>
/// A watched folder on a network share: the sign-in the platform put in the sealed configuration signs the service in for one round, the share's own
/// failures become fixed codes, and the password is never in anything that is shown or logged.
/// </summary>
public sealed class FolderShareAccessTests : IDisposable
{
    private const string Device = "EXPORTS-1";
    private const string Folder = @"\\fileserver\hr\exports\attendance";

    private readonly string _data = Path.Combine(Path.GetTempPath(), "robeem-share-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    [Theory]
    [InlineData(@"\\fileserver\hr", @"\\fileserver\hr")]
    [InlineData(@"\\fileserver\hr\", @"\\fileserver\hr")]
    [InlineData(@"\\fileserver\hr\exports\attendance", @"\\fileserver\hr")]
    [InlineData(@"\\10.0.0.5\Exports$\x", @"\\10.0.0.5\Exports$")]
    [InlineData(@"\\fileserver", null)]
    [InlineData(@"\\fileserver\", null)]
    [InlineData(@"C:\Exports", null)]
    [InlineData(@"Z:\Exports", null)]
    [InlineData("/srv/exports", null)]
    [InlineData(@"\\?\C:\Exports", null)]
    [InlineData(@"\\.\pipe\x", null)]
    public void TheShareOfAPath_IsItsServerAndFirstFolder_AndOnlyANetworkPathHasOne(string path, string? expected) =>
        Assert.Equal(expected, ShareRoots.Of(path));

    [Fact]
    public void AFolderWithNoCredentials_IsOpenedAsTheServiceIs_AndNothingIsConnected()
    {
        var connector = new FakeShareConnector(ShareConnectOutcome.Connected);

        using (var session = Access(connector, credentials: false).Open(Device, Folder))
        {
            Assert.Null(session.Failure);
        }

        Assert.Empty(connector.Connected);
        Assert.Empty(connector.Disconnected);
    }

    [Fact]
    public void AFolderWithCredentials_SignsInToItsShare_ForTheRound_AndSignsOutAfterwards()
    {
        var connector = new FakeShareConnector(ShareConnectOutcome.Connected);

        using (var session = Access(connector).Open(Device, Folder))
        {
            Assert.Null(session.Failure);
            Assert.Equal([(@"\\fileserver\hr", "DOMAIN\\svc-attendance", "s3cret")], connector.Connected);
            Assert.Empty(connector.Disconnected);
        }

        Assert.Equal([@"\\fileserver\hr"], connector.Disconnected);
    }

    [Fact]
    public void ADeviceOnlyUsesItsOwnCredentials()
    {
        var connector = new FakeShareConnector(ShareConnectOutcome.Connected);

        using var session = Access(connector).Open("OTHER-DEVICE", Folder);

        Assert.Null(session.Failure);
        Assert.Empty(connector.Connected);
    }

    [Theory]
    [InlineData(ShareConnectOutcome.AccessDenied, "FolderAccessDenied")]
    [InlineData(ShareConnectOutcome.NotFound, "FolderNotFound")]
    [InlineData(ShareConnectOutcome.Unsupported, "Other")]
    [InlineData(ShareConnectOutcome.Failed, "Other")]
    public void AShareThatCannotBeOpened_GivesAFixedCode_NeverThePassword_AndNothingToSignOutOf(ShareConnectOutcome outcome, string code)
    {
        var connector = new FakeShareConnector(outcome, code: 1326);

        var session = Access(connector).Open(Device, Folder);
        session.Dispose();

        Assert.Equal(code, session.Failure!.Code);
        Assert.Contains(code, AgentProtocol.ErrorCodes);
        Assert.DoesNotContain("s3cret", session.Failure.Message, StringComparison.Ordinal);
        Assert.Equal(1326, session.OsCode);
        Assert.Empty(connector.Disconnected);
    }

    [Fact]
    public void CredentialsForAFolderThatIsNotOnANetworkShare_AreAMistakeSaidPlainly_NotSilentlyIgnored()
    {
        var connector = new FakeShareConnector(ShareConnectOutcome.Connected);

        using var session = Access(connector).Open(Device, @"C:\Exports");

        Assert.Equal("Other", session.Failure!.Code);
        Assert.Contains("not a network share", session.Failure.Message, StringComparison.Ordinal);
        Assert.Empty(connector.Connected);
    }

    [Fact]
    public async Task ADeniedShare_MakesTheFolderUnreachableWithItsOwnCode_AndTheAgentReadsNothing()
    {
        var state = new AgentStateStore(_data);
        var options = new AgentOptions { BaseUrl = "https://example.test", TenantId = "demo", Token = "rbm_x_y", AgentKey = "x" };
        var poller = new FolderPoller(
            new AgentRuntime(_data),
            state,
            new CloudClient(new HttpClient(new RefusingHandler()) { BaseAddress = new Uri("https://example.test/") }, Options.Create(options)),
            Options.Create(options),
            TimeProvider.System,
            NullLogger<FolderPoller>.Instance,
            Access(new FakeShareConnector(ShareConnectOutcome.AccessDenied, code: 1326)));
        var folder = new AgentDeviceAssignment { DeviceId = 7, ExternalDeviceId = Device, Name = "HR exports", DriverKey = AgentProtocol.FolderDriver, Host = Folder, TimeZoneId = "Asia/Beirut" };

        var result = await poller.ScanAsync(folder, CancellationToken.None);

        var device = state.Get(7);
        Assert.Equal((AgentProtocol.Unreachable, "FolderAccessDenied"), (device.ConnectionState, device.ErrorCode));
        Assert.DoesNotContain("s3cret", device.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal(1, result.Failed);
    }

    [Theory]
    [InlineData(0, ShareConnectOutcome.Connected)]
    [InlineData(5, ShareConnectOutcome.AccessDenied)]
    [InlineData(86, ShareConnectOutcome.AccessDenied)]
    [InlineData(1219, ShareConnectOutcome.AccessDenied)]
    [InlineData(1326, ShareConnectOutcome.AccessDenied)]
    [InlineData(1909, ShareConnectOutcome.AccessDenied)]
    [InlineData(53, ShareConnectOutcome.NotFound)]
    [InlineData(67, ShareConnectOutcome.NotFound)]
    [InlineData(1231, ShareConnectOutcome.NotFound)]
    [InlineData(1, ShareConnectOutcome.Failed)]
    [InlineData(12345, ShareConnectOutcome.Failed)]
    public void WindowsErrorNumbers_AreSortedIntoTheFewOutcomesTheAgentReports(int windowsError, ShareConnectOutcome expected) =>
        Assert.Equal(expected, WindowsShareConnector.Classify(windowsError));

    [Fact]
    public void TheCredentialsRecord_NeverPrintsThePassword() =>
        Assert.DoesNotContain("s3cret", new ShareCredentials("svc", "s3cret").ToString(), StringComparison.Ordinal);

    [Fact]
    public void TheSignInsAreReadFromTheSealedConfigurationsSharesSection_ByDeviceId_IgnoringCase()
    {
        const string json = """
            { "Agent": { "Token": "rbm_x_y" },
              "Shares": { "EXPORTS-1": { "UserName": " DOMAIN\\svc ", "Password": "s3cret" }, "NO-USER": { "Password": "x" }, "BLANK": { "UserName": " ", "Password": "x" } } }
            """;

        var set = ShareCredentialSet.FromJson(Encoding.UTF8.GetBytes(json));

        Assert.Equal(new ShareCredentials("DOMAIN\\svc", "s3cret"), set.Find("exports-1"));
        Assert.Null(set.Find("NO-USER"));
        Assert.Null(set.Find("BLANK"));
        Assert.Null(set.Find("OTHER"));
    }

    [Theory]
    [InlineData("""{ "Agent": { "Token": "rbm_x_y" } }""")]
    [InlineData("""{ "Shares": [] }""")]
    [InlineData("""{ "Shares": "none" }""")]
    [InlineData("""{ "Shares": { "EXPORTS-1": "text" } }""")]
    public void AConfigurationWithoutUsableShares_HasNoSignIns(string json) =>
        Assert.Null(ShareCredentialSet.FromJson(Encoding.UTF8.GetBytes(json)).Find(Device));

    [Fact]
    public void ADevicesLocalJsonFile_CannotAddASignIn()
    {
        // The sign-ins have one source, the sealed configuration: nothing in the host's configuration (where devices.local.json is read) is looked at.
        var folder = Path.Combine(_data, "config");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "devices.local.json"), """{ "Devices": { "EXPORTS-1": { "Share": { "UserName": "x", "Password": "y" } } } }""");

        var set = ShareCredentialSet.FromJson("""{ "Agent": { "Token": "rbm_x_y" } }"""u8);
        var connector = new FakeShareConnector(ShareConnectOutcome.Connected);

        using var session = new FolderShareAccess(set, connector).Open(Device, Folder);

        Assert.Null(session.Failure);
        Assert.Empty(connector.Connected);
    }

    private static FolderShareAccess Access(IShareConnector connector, bool credentials = true) =>
        new(credentials ? new ShareCredentialSet([new(Device, new ShareCredentials("DOMAIN\\svc-attendance", "s3cret"))]) : ShareCredentialSet.Empty, connector);

    private sealed class RefusingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Nothing may be sent for a folder that could not be opened.");
    }
}
