using System.Text;
using robeem.Agent;
using robeem.Agent.Instances;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Tests.OfficeAgent;

/// <summary>
/// What the installer does with a package when an agent is already on the computer: the same agent is replaced, another one becomes an additional
/// instance of its own. (The cases with a single agent are in <see cref="ConfigImportTests"/>.)
/// </summary>
public sealed class ConfigImportInstancesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "robeem-import-instances-" + Guid.NewGuid().ToString("N"));
    private readonly string _package;
    private readonly string _install;
    private readonly string _data;
    private readonly FakeServiceRegistrar _services = new();
    private readonly StringWriter _error = new();

    public ConfigImportInstancesTests()
    {
        _package = Path.Combine(_root, "package");
        _install = Path.Combine(_root, "install");
        _data = Path.Combine(_root, "data");
        Directory.CreateDirectory(_package);
    }

    private string DefaultBin => Path.Combine(_install, "agent.bin");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void TheFirstAgent_BecomesTheDefaultAgent_AndNoInstanceIsMade()
    {
        Assert.Equal(0, Import("aaa111"));

        Assert.Equal("aaa111", AgentInstances.KeyOf(AgentConfigFile.ReadJson(DefaultBin)));
        Assert.Empty(_services.Services);
        Assert.False(Directory.Exists(AgentInstances.InstancesFolder(_data)));
    }

    [Fact]
    public void ThePackageOfTheSameAgent_ReplacesTheDefaultAgent()
    {
        Import("aaa111");

        Assert.Equal(0, Import("aaa111", token: "rbm_aaa111_new"));

        Assert.Contains("rbm_aaa111_new", Encoding.UTF8.GetString(AgentConfigFile.ReadJson(DefaultBin)), StringComparison.Ordinal);
        Assert.Empty(_services.Services);
    }

    [Fact]
    public void ThePackageOfAnotherAgent_BecomesAnInstanceOnPort5200_AndTheFirstAgentIsUntouched()
    {
        Import("aaa111");
        var before = File.ReadAllBytes(DefaultBin);

        Assert.Equal(0, Import("bbb222"));

        Assert.Equal(before, File.ReadAllBytes(DefaultBin));
        var info = Assert.Single(Installer().List());
        Assert.Equal(("bbb222", 5200), (info.Key, info.StatusPort));
        Assert.True(_services.Exists("RobeemAgent-bbb222"));
        Assert.False(_services.Services["RobeemAgent-bbb222"].Running);
    }

    [Fact]
    public void AThirdAgent_GetsPort5201_AndAnAgentSentAgain_KeepsItsPort()
    {
        Import("aaa111");
        Import("bbb222");
        Import("ccc333");

        Assert.Equal(0, Import("bbb222", token: "rbm_bbb222_new"));

        Assert.Equal([("bbb222", 5200), ("ccc333", 5201)], Installer().List().Select(i => (i.Key, i.StatusPort)).ToArray());
        Assert.Equal(2, _services.Services.Count);
    }

    [Fact]
    public void AnInstalledDefaultAgentWhoseKeyCannotBeRead_IsReplacedAsBefore()
    {
        Directory.CreateDirectory(_install);
        File.WriteAllText(DefaultBin, "old");

        Assert.Equal(0, Import("bbb222"));

        Assert.Equal("bbb222", AgentInstances.KeyOf(AgentConfigFile.ReadJson(DefaultBin)));
        Assert.Empty(_services.Services);
    }

    [Fact]
    public void AnInstalledPlainAgentJson_IsComparedToo()
    {
        Directory.CreateDirectory(_install);
        File.WriteAllBytes(Path.Combine(_install, "agent.json"), InstanceInstallerTests.Config("aaa111", "A"));

        Assert.Equal(0, Import("bbb222"));

        Assert.Equal(["bbb222"], Installer().List().Select(i => i.Key).ToArray());
        Assert.True(File.Exists(Path.Combine(_install, "agent.json")));
    }

    [Fact]
    public void WithNoInstallerForInstances_APackageAlwaysReplacesTheOnlyAgent()
    {
        WritePackage(InstanceInstallerTests.Config("aaa111", "A"));
        Assert.Equal(0, ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error, restrictAccess: false, instances: null));
        WritePackage(InstanceInstallerTests.Config("bbb222", "B"));
        Assert.Equal(0, ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error, restrictAccess: false, instances: null));

        Assert.Equal("bbb222", AgentInstances.KeyOf(AgentConfigFile.ReadJson(DefaultBin)));
    }

    [Fact]
    public void WithNoPackage_TheInstalledAgentsStay()
    {
        Import("aaa111");
        Import("bbb222");
        File.Delete(Path.Combine(_package, "agent.bin"));

        Assert.Equal(0, ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error, restrictAccess: false, instances: Installer()));

        Assert.Equal("aaa111", AgentInstances.KeyOf(AgentConfigFile.ReadJson(DefaultBin)));
        Assert.Equal(["bbb222"], Installer().List().Select(i => i.Key).ToArray());
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{ "Agent": { "AgentKey": "bbb222", "BaseUrl": "ftp://x", "TenantId": "demo", "Token": "rbm_bbb222_secret" } }""")]
    public void AnUnusablePackage_StopsTheInstall_AndChangesNothing(string json)
    {
        Import("aaa111");
        var before = File.ReadAllBytes(DefaultBin);
        WritePackage(Encoding.UTF8.GetBytes(json));

        Assert.Equal(1, ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error, restrictAccess: false, instances: Installer()));

        Assert.Equal(before, File.ReadAllBytes(DefaultBin));
        Assert.Empty(Installer().List());
        Assert.DoesNotContain("rbm_", _error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnotherAgentWhoseKeyIsNotSafeInAServiceName_StopsTheInstall_WithoutQuotingTheToken()
    {
        Import("aaa111");

        Assert.Equal(1, Import("BAD KEY", token: "rbm_secret_value"));

        Assert.Contains("agent key", _error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("rbm_secret_value", _error.ToString(), StringComparison.Ordinal);
        Assert.Empty(_services.Services);
    }

    [Fact]
    public void AServiceThatCannotBeMade_StopsTheInstall_AndTheMessageHoldsNoToken()
    {
        Import("aaa111");
        var installer = new InstanceInstaller(new RefusingRegistrar(), _data, "robeem.Agent.exe", _ => true, restrictAccess: false);
        WritePackage(InstanceInstallerTests.Config("bbb222", "B", "rbm_bbb222_secret"));

        Assert.Equal(1, ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error, restrictAccess: false, instances: installer));

        Assert.Contains("could not be added", _error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("rbm_bbb222_secret", _error.ToString(), StringComparison.Ordinal);
    }

    private int Import(string key, string token = "")
    {
        WritePackage(InstanceInstallerTests.Config(key, key.ToUpperInvariant(), token));
        return ConfigImport.Run(Path.Combine(_package, "x.msi"), _install, _error, restrictAccess: false, instances: Installer());
    }

    private InstanceInstaller Installer() => new(_services, _data, Path.Combine(_install, "robeem.Agent.exe"), _ => true, restrictAccess: false);

    private void WritePackage(byte[] json) =>
        File.WriteAllBytes(Path.Combine(_package, "agent.bin"), AgentConfigProtection.Protect(json));

    private sealed class RefusingRegistrar : IServiceRegistrar
    {
        public bool Exists(string serviceName) => false;

        public void Create(string serviceName, string displayName, string description, string exePath, string key) =>
            throw new ServiceRegistrarException("Could not create the service (sc.exe exit code 5): Access is denied.");

        public void Start(string serviceName) => throw new NotSupportedException();

        public void Stop(string serviceName) => throw new NotSupportedException();

        public void Delete(string serviceName) => throw new NotSupportedException();
    }
}
