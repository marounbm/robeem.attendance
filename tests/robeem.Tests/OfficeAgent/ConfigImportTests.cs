using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using robeem.Agent;

namespace robeem.Tests.OfficeAgent;

/// <summary>The MSI has the agent copy the package's agent.json to where the service reads it, without the token ever on a command line.</summary>
public sealed class ConfigImportTests : IDisposable
{
    private const string Valid = """{ "Agent": { "BaseUrl": "https://attendance.example.com", "TenantId": "demo", "AgentKey": "key1", "Token": "rbm_key1_secret", "Name": "PC" } }""";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "robeem-import-" + Guid.NewGuid().ToString("N"));
    private readonly string _package;
    private readonly string _install;
    private readonly StringWriter _error = new();

    public ConfigImportTests()
    {
        _package = Path.Combine(_root, "package");
        _install = Path.Combine(_root, "install");
        Directory.CreateDirectory(_package);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void TheAgentJsonBesideTheInstaller_IsCopiedToTheInstallFolder()
    {
        File.WriteAllText(Path.Combine(_package, "agent.json"), Valid);

        var exitCode = ConfigImport.Run(Path.Combine(_package, "robeem-agent-win-x64.msi"), _install, _error, restrictAccess: false);

        Assert.Equal(0, exitCode);
        Assert.Equal(Valid, File.ReadAllText(Path.Combine(_install, "agent.json")));
        Assert.Equal(string.Empty, _error.ToString());
    }

    [Fact]
    public void ANewPackage_ReplacesTheInstalledConfiguration()
    {
        Directory.CreateDirectory(_install);
        File.WriteAllText(Path.Combine(_install, "agent.json"), "old");
        File.WriteAllText(Path.Combine(_package, "agent.json"), Valid);

        Assert.Equal(0, ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error, restrictAccess: false));

        Assert.Equal(Valid, File.ReadAllText(Path.Combine(_install, "agent.json")));
    }

    [Fact]
    public void WithNoPackageBesideIt_AnInstalledConfigurationStays_AndNoneIsAFailureThatSaysWhy()
    {
        var installer = Path.Combine(_package, "x.msi");
        Assert.Equal(1, ConfigImport.Run(installer, _install, _error));
        Assert.Contains("Unzip the whole package", _error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_install, "agent.json")));

        Directory.CreateDirectory(_install);
        File.WriteAllText(Path.Combine(_install, "agent.json"), "installed");
        Assert.Equal(0, ConfigImport.Run(installer, _install, new StringWriter()));
        Assert.Equal("installed", File.ReadAllText(Path.Combine(_install, "agent.json")));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("{}")]
    [InlineData("""{ "Agent": { "BaseUrl": "ftp://x", "TenantId": "demo", "Token": "t" } }""")]
    [InlineData("""{ "Agent": { "BaseUrl": "https://x", "TenantId": "demo" } }""")]
    public void AConfigurationTheAgentCouldNotRun_StopsTheInstall_AndIsNotInstalled(string json)
    {
        File.WriteAllText(Path.Combine(_package, "agent.json"), json);

        var exitCode = ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error);

        Assert.Equal(1, exitCode);
        Assert.Contains("cannot be used", _error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_install, "agent.json")));
        Assert.DoesNotContain("rbm_", _error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void OnWindows_TheCopyIsReadableOnlyBySystemAndAdministrators()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        File.WriteAllText(Path.Combine(_package, "agent.json"), Valid);
        ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error);

        var rules = new FileInfo(Path.Combine(_install, "agent.json")).GetAccessControl()
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToList();

        Assert.All(rules, rule => Assert.False(rule.IsInherited));
        Assert.Equal(
            [new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)],
            rules.Select(rule => (SecurityIdentifier)rule.IdentityReference).OrderBy(sid => sid.Value, StringComparer.Ordinal));
    }
}
