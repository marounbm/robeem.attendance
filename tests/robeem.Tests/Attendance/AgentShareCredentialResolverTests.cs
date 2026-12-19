using robeem.Application.Attendance;
using robeem.DataModel;

namespace robeem.Tests.Attendance;

/// <summary>
/// The share sign-ins that go into an agent's configuration: only for that agent's folder devices whose address is a network share, only
/// where the folder's connection names a secret, and refused with the reason (never the secret) when the secret is missing or malformed.
/// </summary>
public sealed class AgentShareCredentialResolverTests : IDisposable
{
    private const string Share = @"\\fileserver\hr\exports";

    private readonly TestDatabase _database = new();
    private readonly FakeSecretStore _secrets = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task AFolderOnAShare_WhoseConnectionNamesASecret_GetsItsSignIn()
    {
        Seed(Share, secretRef: "hr-share");
        _secrets.Set("hr-share", """{"userName":"DOMAIN\\svc","password":"s3cret"}""");

        var result = await ResolveAsync("agent1");

        Assert.True(result.Succeeded);
        Assert.Equal([new AgentShareSecret("EXPORTS-1", "DOMAIN\\svc", "s3cret")], result.Shares);
    }

    [Fact]
    public async Task TheSecretsPropertyNamesAreReadIgnoringCase()
    {
        Seed(Share, secretRef: "hr-share");
        _secrets.Set("hr-share", """{"UserName":"svc","Password":"s3cret"}""");

        Assert.Equal("svc", (await ResolveAsync("agent1")).Shares.Single().UserName);
    }

    [Theory]
    [InlineData(@"C:\Exports")]
    [InlineData("/srv/exports")]
    [InlineData(@"\\fileserver")]
    public async Task AFolderThatIsNotOnANetworkShare_NeverGetsASignIn_EvenWithASecretNamed(string path)
    {
        Seed(path, secretRef: "hr-share");
        _secrets.Set("hr-share", """{"userName":"svc","password":"s3cret"}""");

        var result = await ResolveAsync("agent1");

        Assert.True(result.Succeeded);
        Assert.Empty(result.Shares);
    }

    [Fact]
    public async Task AShareFolderWithNoSecretNamed_IsOpenedAsTheServiceIs()
    {
        Seed(Share, secretRef: string.Empty);

        var result = await ResolveAsync("agent1");

        Assert.True(result.Succeeded);
        Assert.Empty(result.Shares);
    }

    [Fact]
    public async Task AnotherAgentsFolder_IsNotInThisAgentsConfiguration()
    {
        Seed(Share, secretRef: "hr-share");
        _secrets.Set("hr-share", """{"userName":"svc","password":"s3cret"}""");

        Assert.Empty((await ResolveAsync("someone-else")).Shares);
    }

    [Fact]
    public async Task AMachine_NeverGetsAShareSignIn()
    {
        Seed(Share, secretRef: "hr-share", connectorKey: "zkteco-agent");
        _secrets.Set("hr-share", """{"userName":"svc","password":"s3cret"}""");

        Assert.Empty((await ResolveAsync("agent1")).Shares);
    }

    [Fact]
    public async Task ASecretThatIsNotConfigured_IsRefusedWithItsNameAndTheFolder_NotWithAnySecret()
    {
        Seed(Share, secretRef: "hr-share");

        var result = await ResolveAsync("agent1");

        Assert.False(result.Succeeded);
        Assert.Empty(result.Shares);
        Assert.Contains("'hr-share'", result.Problem, StringComparison.Ordinal);
        Assert.Contains("HR exports", result.Problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json s3cret")]
    [InlineData("""["svc","s3cret"]""")]
    [InlineData("""{"password":"s3cret"}""")]
    [InlineData("""{"userName":" ","password":"s3cret"}""")]
    [InlineData("""{"userName":5,"password":"s3cret"}""")]
    public async Task ASecretThatIsNotAUserNameAndAPassword_IsRefused_WithoutRepeatingIt(string secret)
    {
        Seed(Share, secretRef: "hr-share");
        _secrets.Set("hr-share", secret);

        var result = await ResolveAsync("agent1");

        Assert.False(result.Succeeded);
        Assert.Contains("userName", result.Problem, StringComparison.Ordinal);
        Assert.DoesNotContain("s3cret", result.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSignInOfADevicesOwnConnection_IsUsedInsteadOfTheIntegrationsDefault()
    {
        Seed(Share, secretRef: "default-share", deviceSecretRef: "own-share");
        _secrets.Set("default-share", """{"userName":"default","password":"x"}""");
        _secrets.Set("own-share", """{"userName":"own","password":"y"}""");

        Assert.Equal("own", (await ResolveAsync("agent1")).Shares.Single().UserName);
    }

    [Fact]
    public void ThePasswordIsNeverPrinted() =>
        Assert.DoesNotContain("s3cret", new AgentShareSecret("D", "svc", "s3cret").ToString(), StringComparison.Ordinal);

    private async Task<AgentShareResolution> ResolveAsync(string agentKey)
    {
        using var db = _database.CreateContext(TestDatabase.TenantA);
        return await new AgentShareCredentialResolver(db, _secrets).ResolveAsync(agentKey, CancellationToken.None);
    }

    private void Seed(string host, string secretRef, string connectorKey = "folder-agent", string? deviceSecretRef = null)
    {
        using var db = _database.CreateContext(TestDatabase.TenantA);
        var integration = new AttendanceIntegration { ConnectorKey = connectorKey, DisplayName = "Exports" };
        var connection = new AttendanceConnection
        {
            Integration = integration,
            Name = "Office PC",
            IsDefault = true,
            Transport = AttendanceTransport.DeviceSdk,
            AuthMethod = ConnectionAuthMethod.AgentToken,
            Settings = """{"agentId":"agent1"}""",
            SecretRef = secretRef,
        };
        var own = deviceSecretRef is null
            ? null
            : new AttendanceConnection
            {
                Integration = integration,
                Name = "Own",
                Transport = AttendanceTransport.DeviceSdk,
                AuthMethod = ConnectionAuthMethod.AgentToken,
                Settings = """{"agentId":"agent1"}""",
                SecretRef = deviceSecretRef,
            };
        var device = new AttendanceDevice { Integration = integration, Connection = own, ExternalDeviceId = "EXPORTS-1", Name = "HR exports", TimeZoneId = "Asia/Beirut", Host = host };
        db.AddRange(connection, device);
        db.SaveChanges();
    }
}
