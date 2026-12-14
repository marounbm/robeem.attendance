using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using robeem.Agent;
using robeem.Agent.Instances;

namespace robeem.Tests.OfficeAgent;

/// <summary>Names, folders, keys and ports of the agents that share one computer.</summary>
public sealed class AgentInstancesTests
{
    [Fact]
    public void AnInstance_HasItsOwnServiceAndFolder_UnderTheDefaultAgentsDataFolder()
    {
        var root = Path.Combine("data", "robeem Agent");

        Assert.Equal("RobeemAgent-0123456789ab", AgentInstances.ServiceName("0123456789ab"));
        Assert.Equal(Path.Combine(root, "instances", "0123456789ab"), AgentInstances.Folder(root, "0123456789ab"));
        Assert.Equal(Path.Combine(root, "instances", "0123456789ab", "agent.bin"), AgentInstances.ConfigPath(root, "0123456789ab"));
        Assert.NotEqual(AgentInstances.DefaultServiceName, AgentInstances.ServiceName("0123456789ab"));
    }

    [Theory]
    [InlineData("0123456789ab", true)]
    [InlineData("key1", true)]
    [InlineData("a", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("..", false)]
    [InlineData("a/b", false)]
    [InlineData(@"a\b", false)]
    [InlineData("a b", false)]
    [InlineData("KEY", false)]
    [InlineData("key-1", false)]
    [InlineData("0123456789012345678901234567890123", false)]
    public void AKey_IsAcceptedOnlyWhenItIsSafeInAServiceNameAndAFolderName(string? key, bool valid) =>
        Assert.Equal(valid, AgentInstances.IsValidKey(key));

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData(@"a\..\b")]
    public void ANameOrFolder_IsNeverMadeFromAKeyThatIsNotValid(string key)
    {
        Assert.Throws<ArgumentException>(() => AgentInstances.ServiceName(key));
        Assert.Throws<ArgumentException>(() => AgentInstances.Folder("root", key));
    }

    [Fact]
    public void ThePortIsTheFirstOneFrom5200_ThatIsNeitherTakenNorBusy()
    {
        Assert.Equal(5200, AgentInstances.NextFreePort([], _ => true));
        Assert.Equal(5202, AgentInstances.NextFreePort([5200, 5201], _ => true));
        Assert.Equal(5203, AgentInstances.NextFreePort([5200], port => port != 5201 && port != 5202));
        Assert.Equal(5200, AgentInstances.NextFreePort([AgentInstances.DefaultPort], _ => true));
    }

    [Fact]
    public void WithNoPortLeft_AllocationSaysSoInsteadOfLooping() =>
        Assert.Throws<InvalidOperationException>(() => AgentInstances.NextFreePort([], _ => false));

    [Fact]
    public void ABusyLoopbackPort_IsReportedBusy_AndAFreeOneFree()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var busy = ((IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            Assert.False(AgentInstances.IsPortFree(busy));
        }
        finally
        {
            listener.Stop();
        }

        Assert.True(AgentInstances.IsPortFree(busy));
    }

    [Fact]
    public void TheConfigurationIsReadForItsKeyNamePort_AndNothingOfItEverEscapesAnError()
    {
        var json = Encoding.UTF8.GetBytes("""{ "Agent": { "AgentKey": "abc", "Name": "Floor 2", "StatusPort": 5201, "Token": "rbm_abc_secret" } }""");

        Assert.Equal("abc", AgentInstances.KeyOf(json));
        Assert.Equal("Floor 2", AgentInstances.NameOf(json));
        Assert.Equal(5201, AgentInstances.PortOf(json));
        Assert.Null(AgentInstances.KeyOf(Encoding.UTF8.GetBytes("{ not json rbm_abc_secret")));
        Assert.Null(AgentInstances.PortOf(Encoding.UTF8.GetBytes("""{ "Agent": { "AgentKey": "abc" } }""")));
    }

    [Fact]
    public void TheInstanceSettings_AreWrittenIntoTheAgentSection_AndTheRestIsKept()
    {
        var json = Encoding.UTF8.GetBytes("""{ "Agent": { "AgentKey": "abc", "Token": "rbm_abc_secret" } }""");

        var merged = AgentInstances.WithInstanceSettings(json, 5201, @"D:\data\abc");

        Assert.Equal(5201, AgentInstances.PortOf(merged));
        Assert.Equal(@"D:\data\abc", JsonNode.Parse(merged)!["Agent"]!["DataFolder"]!.ToString());
        Assert.Equal("abc", AgentInstances.KeyOf(merged));
        Assert.Contains("rbm_abc_secret", Encoding.UTF8.GetString(merged), StringComparison.Ordinal);
    }
}
