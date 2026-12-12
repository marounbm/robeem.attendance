using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using robeem.Agent;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Tests.OfficeAgent;

/// <summary>The installer has the agent import the package's agent.bin to where the agent reads it, without the token ever on a command line.</summary>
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
    public void TheAgentBinBesideTheInstaller_IsImportedIntoTheInstallFolder_AndTheAgentCanReadItThere()
    {
        WritePackage(Valid);

        var exitCode = ConfigImport.Run(Path.Combine(_package, "robeem-agent-win-x64.msi"), _install, _error, restrictAccess: false);

        Assert.Equal(0, exitCode);
        Assert.Equal(Valid, Encoding.UTF8.GetString(AgentConfigFile.ReadJson(Path.Combine(_install, "agent.bin"))));
        Assert.Equal(string.Empty, _error.ToString());

        // What is kept is not readable text.
        Assert.DoesNotContain("rbm_key1_secret", Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(_install, "agent.bin"))), StringComparison.Ordinal);
    }

    [Fact]
    public void ANewPackage_ReplacesTheInstalledConfiguration()
    {
        Directory.CreateDirectory(_install);
        File.WriteAllText(Path.Combine(_install, "agent.bin"), "old");
        WritePackage(Valid);

        Assert.Equal(0, ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error, restrictAccess: false));

        Assert.Equal(Valid, Encoding.UTF8.GetString(AgentConfigFile.ReadJson(Path.Combine(_install, "agent.bin"))));
    }

    [Fact]
    public void AnImportedAgentBin_RemovesThePlainTextAgentJsonOfAnEarlierPackage()
    {
        Directory.CreateDirectory(_install);
        File.WriteAllText(Path.Combine(_install, "agent.json"), Valid);
        WritePackage(Valid);

        Assert.Equal(0, ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error, restrictAccess: false));

        Assert.False(File.Exists(Path.Combine(_install, "agent.json")));
        Assert.True(File.Exists(Path.Combine(_install, "agent.bin")));
    }

    [Fact]
    public void WithNoPackageBesideIt_AnInstalledConfigurationStays_AndNoneIsAFailureThatSaysWhy()
    {
        var installer = Path.Combine(_package, "x.msi");
        Assert.Equal(1, ConfigImport.Run(installer, _install, _error));
        Assert.Contains("Unzip the whole package", _error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_install, "agent.bin")));

        Directory.CreateDirectory(_install);
        File.WriteAllText(Path.Combine(_install, "agent.bin"), "installed");
        Assert.Equal(0, ConfigImport.Run(installer, _install, new StringWriter()));
        Assert.Equal("installed", File.ReadAllText(Path.Combine(_install, "agent.bin")));
    }

    [Fact]
    public void AnInstalledPlainAgentJson_IsEnoughForARepairWithNoPackage()
    {
        Directory.CreateDirectory(_install);
        File.WriteAllText(Path.Combine(_install, "agent.json"), Valid);

        Assert.Equal(0, ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error));
        Assert.True(File.Exists(Path.Combine(_install, "agent.json")));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("{}")]
    [InlineData("""{ "Agent": { "BaseUrl": "ftp://x", "TenantId": "demo", "Token": "t" } }""")]
    [InlineData("""{ "Agent": { "BaseUrl": "https://x", "TenantId": "demo" } }""")]
    public void AConfigurationTheAgentCouldNotRun_StopsTheInstall_AndIsNotInstalled(string json)
    {
        WritePackage(json);

        var exitCode = ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error);

        Assert.Equal(1, exitCode);
        Assert.Contains("cannot be used", _error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_install, "agent.bin")));
        Assert.DoesNotContain("rbm_", _error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("plain text, not an agent.bin")]
    [InlineData("""{ "Agent": { "BaseUrl": "https://x", "TenantId": "demo", "Token": "rbm_key1_secret" } }""")]
    public void AFileThatIsNotASealedAgentBin_StopsTheInstall_WithoutQuotingIt(string content)
    {
        File.WriteAllText(Path.Combine(_package, "agent.bin"), content);

        var exitCode = ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error);

        Assert.Equal(1, exitCode);
        Assert.Contains("not an agent.bin made by robeem", _error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("rbm_key1_secret", _error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_install, "agent.bin")));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void OnWindows_TheCopyIsReadableOnlyBySystemAndAdministrators()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        WritePackage(Valid);
        ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error);

        // The file cannot be read back here: it is closed to everyone but the system and administrators, which is what is checked.
        var path = Path.Combine(_install, "agent.bin");
        var rules = new FileInfo(path).GetAccessControl()
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToList();

        Assert.All(rules, rule => Assert.False(rule.IsInherited));
        Assert.Equal(
            [new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)],
            rules.Select(rule => (SecurityIdentifier)rule.IdentityReference).OrderBy(sid => sid.Value, StringComparer.Ordinal));
    }

    private void WritePackage(string json) =>
        File.WriteAllBytes(Path.Combine(_package, "agent.bin"), AgentConfigProtection.Protect(Encoding.UTF8.GetBytes(json)));
}
