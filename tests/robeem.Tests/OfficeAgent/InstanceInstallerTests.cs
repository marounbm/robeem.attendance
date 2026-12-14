using System.Text;
using System.Text.Json.Nodes;
using robeem.Agent;
using robeem.Agent.Instances;

namespace robeem.Tests.OfficeAgent;

/// <summary>Adding, replacing, removing and listing the additional agents of a computer, against a fake service manager.</summary>
public sealed class InstanceInstallerTests : IDisposable
{
    private const string Exe = @"C:\Program Files\robeem Agent\robeem.Agent.exe";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "robeem-instances-" + Guid.NewGuid().ToString("N"));
    private readonly FakeServiceRegistrar _services = new();
    private readonly HashSet<int> _busy = [];

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void ANewInstance_GetsItsOwnServiceFolderAndTheFirstFreePort_AndIsStartedWhenAsked()
    {
        var installer = Installer();

        var change = installer.AddOrReplace(Config("aaa111", "Floor 1"), start: true);

        Assert.Equal(InstanceChange.Added, change);
        var service = Assert.Single(_services.Services);
        Assert.Equal("RobeemAgent-aaa111", service.Key);
        Assert.Equal(Exe, service.Value.ExePath);
        Assert.Equal("aaa111", service.Value.Key);
        Assert.True(service.Value.Running);
        Assert.Contains("Floor 1", service.Value.DisplayName, StringComparison.Ordinal);
        Assert.Contains("Floor 1", service.Value.Description, StringComparison.Ordinal);

        var sealedJson = AgentConfigFile.ReadJson(AgentInstances.ConfigPath(_root, "aaa111"));
        Assert.Equal(5200, AgentInstances.PortOf(sealedJson));
        Assert.Equal(AgentInstances.Folder(_root, "aaa111"), JsonNode.Parse(sealedJson)!["Agent"]!["DataFolder"]!.ToString());

        // What is kept is not readable text: the token is nowhere in the file but sealed.
        Assert.DoesNotContain("rbm_aaa111_secret", Encoding.UTF8.GetString(File.ReadAllBytes(AgentInstances.ConfigPath(_root, "aaa111"))), StringComparison.Ordinal);
    }

    [Fact]
    public void WhileTheInstallerRuns_AnInstanceIsRegisteredButNotStarted()
    {
        Installer().AddOrReplace(Config("aaa111", "Floor 1"), start: false);

        Assert.False(Assert.Single(_services.Services).Value.Running);
        Assert.DoesNotContain("start RobeemAgent-aaa111", _services.Calls);
    }

    [Fact]
    public void EachInstance_TakesTheNextPort_SkippingTheDefaultAgentsAndABusyOne()
    {
        _busy.Add(5201);
        var installer = Installer();

        installer.AddOrReplace(Config("aaa111", "A"), start: false);
        installer.AddOrReplace(Config("bbb222", "B"), start: false);
        installer.AddOrReplace(Config("ccc333", "C"), start: false);

        Assert.Equal([5200, 5202, 5203], installer.List().Select(i => i.StatusPort).ToArray());
    }

    [Fact]
    public void ReplacingAnInstance_StopsItWritesTheNewConfigurationKeepsItsPort_AndStartsItAgain()
    {
        var installer = Installer();
        installer.AddOrReplace(Config("aaa111", "A"), start: true);
        installer.AddOrReplace(Config("bbb222", "B"), start: true);
        _services.Calls.Clear();

        var change = installer.AddOrReplace(Config("aaa111", "A renamed", token: "rbm_aaa111_new"), start: true);

        Assert.Equal(InstanceChange.Replaced, change);
        Assert.Equal(["stop RobeemAgent-aaa111", "start RobeemAgent-aaa111"], _services.Calls);
        var info = installer.List().Single(i => i.Key == "aaa111");
        Assert.Equal("A renamed", info.Name);
        Assert.Equal(5200, info.StatusPort);
        Assert.Equal(2, _services.Services.Count);
        Assert.Contains("rbm_aaa111_new", Encoding.UTF8.GetString(AgentConfigFile.ReadJson(AgentInstances.ConfigPath(_root, "aaa111"))), StringComparison.Ordinal);
    }

    [Fact]
    public void AReplacedInstanceWhoseServiceWasDeleted_GetsItsServiceBack()
    {
        var installer = Installer();
        installer.AddOrReplace(Config("aaa111", "A"), start: true);
        _services.Delete("RobeemAgent-aaa111");

        installer.AddOrReplace(Config("aaa111", "A"), start: true);

        Assert.True(Assert.Single(_services.Services).Value.Running);
    }

    [Fact]
    public void RemovingAnInstance_DeletesItsServiceAndConfiguration_ButKeepsItsQueueAndTheOthers()
    {
        var installer = Installer();
        installer.AddOrReplace(Config("aaa111", "A"), start: true);
        installer.AddOrReplace(Config("bbb222", "B"), start: true);
        var queue = Path.Combine(AgentInstances.Folder(_root, "aaa111"), "outbox");
        Directory.CreateDirectory(queue);
        File.WriteAllText(Path.Combine(queue, "1.json"), "punch");

        Assert.True(installer.Remove("aaa111"));

        Assert.False(_services.Exists("RobeemAgent-aaa111"));
        Assert.False(File.Exists(AgentInstances.ConfigPath(_root, "aaa111")));
        Assert.True(File.Exists(Path.Combine(queue, "1.json")));
        Assert.True(_services.Exists("RobeemAgent-bbb222"));
        Assert.Equal(["bbb222"], installer.List().Select(i => i.Key).ToArray());
        Assert.False(installer.Remove("aaa111"));
    }

    [Fact]
    public void ListReportsEachInstance_AndOneWhoseServiceIsMissing()
    {
        var installer = Installer();
        Assert.Empty(installer.List());
        installer.AddOrReplace(Config("bbb222", "B"), start: false);
        installer.AddOrReplace(Config("aaa111", "A"), start: false);
        _services.Delete("RobeemAgent-bbb222");

        var all = installer.List();

        Assert.Equal(["aaa111", "bbb222"], all.Select(i => i.Key).ToArray());
        Assert.True(all[0].ServiceRegistered);
        Assert.False(all[1].ServiceRegistered);
        Assert.Equal("B", all[1].Name);
    }

    [Fact]
    public void StopAllAndStartAll_ReachEveryInstance_AndOneThatFailsDoesNotKeepTheOthersWaiting()
    {
        var installer = Installer();
        installer.AddOrReplace(Config("aaa111", "A"), start: true);
        installer.AddOrReplace(Config("bbb222", "B"), start: true);

        Assert.Empty(installer.StopAll());
        Assert.All(_services.Services.Values, s => Assert.False(s.Running));

        _services.FailToStart.Add("RobeemAgent-aaa111");
        var failed = installer.StartAll();

        Assert.Equal(["aaa111"], failed.ToArray());
        Assert.True(_services.Services["RobeemAgent-bbb222"].Running);
    }

    [Fact]
    public void RemoveAll_RemovesEveryInstance()
    {
        var installer = Installer();
        installer.AddOrReplace(Config("aaa111", "A"), start: true);
        installer.AddOrReplace(Config("bbb222", "B"), start: true);

        Assert.Empty(installer.RemoveAll());

        Assert.Empty(_services.Services);
        Assert.Empty(installer.List());
    }

    [Theory]
    [InlineData("""{ "Agent": { "BaseUrl": "https://x", "TenantId": "demo", "Token": "rbm_x" } }""")]
    [InlineData("""{ "Agent": { "AgentKey": "..\\evil", "BaseUrl": "https://x", "TenantId": "demo", "Token": "rbm_x" } }""")]
    public void AConfigurationWithNoUsableKey_IsNotAnInstance(string json)
    {
        var ex = Assert.Throws<InvalidDataException>(() => Installer().AddOrReplace(Encoding.UTF8.GetBytes(json), start: false));

        Assert.DoesNotContain("rbm_x", ex.Message, StringComparison.Ordinal);
        Assert.Empty(_services.Services);
    }

    internal static byte[] Config(string key, string name, string token = "")
    {
        var secret = token.Length > 0 ? token : $"rbm_{key}_secret";
        return Encoding.UTF8.GetBytes(
            $$"""{ "Agent": { "BaseUrl": "https://attendance.example.com", "TenantId": "demo", "AgentKey": "{{key}}", "Token": "{{secret}}", "Name": "{{name}}" } }""");
    }

    private InstanceInstaller Installer() => new(_services, _root, Exe, port => !_busy.Contains(port), restrictAccess: false);
}
