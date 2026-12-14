using robeem.Agent;
using robeem.Agent.Instances;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Tests.OfficeAgent;

/// <summary>The command-line verbs that add, list and remove the additional agents.</summary>
public sealed class InstanceCommandsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "robeem-commands-" + Guid.NewGuid().ToString("N"));
    private readonly FakeServiceRegistrar _services = new();
    private readonly StringWriter _out = new();
    private readonly StringWriter _error = new();

    public InstanceCommandsTests()
    {
        Directory.CreateDirectory(PackageFolder);
        Directory.CreateDirectory(Path.Combine(_root, "install"));
    }

    private string PackageFolder => Path.Combine(_root, "package");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void AddingAPackageFolder_MakesTheInstanceStartsItAndSaysWhereItsStatusPageIs()
    {
        InstallDefault("aaa111");
        WritePackage("bbb222");

        var exitCode = Run(new AgentCommand(AgentCommandKind.AddInstance, PackageFolder));

        Assert.Equal(0, exitCode);
        Assert.True(_services.Services["RobeemAgent-bbb222"].Running);
        Assert.Contains("http://127.0.0.1:5200/", _out.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("rbm_", _out.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("agent.bin")]
    [InlineData("installer")]
    public void ThePackageCanBeNamedByItsFolderItsAgentBinOrTheInstallerBesideIt(string how)
    {
        WritePackage("bbb222");
        var path = how switch
        {
            "folder" => PackageFolder,
            "agent.bin" => Path.Combine(PackageFolder, "agent.bin"),
            _ => Path.Combine(PackageFolder, "robeem-agent-win-x64.msi"),
        };

        Assert.Equal(0, Run(new AgentCommand(AgentCommandKind.AddInstance, path)));
        Assert.True(_services.Exists("RobeemAgent-bbb222"));
    }

    [Fact]
    public void ThePackageOfTheDefaultAgent_IsNotAddedAsAnInstance()
    {
        InstallDefault("aaa111");
        WritePackage("aaa111");

        Assert.Equal(1, Run(new AgentCommand(AgentCommandKind.AddInstance, PackageFolder)));

        Assert.Contains("already runs", _error.ToString(), StringComparison.Ordinal);
        Assert.Empty(_services.Services);
    }

    [Fact]
    public void AMissingOrUnusablePackage_IsRefused_WithoutQuotingIt()
    {
        Assert.Equal(1, Run(new AgentCommand(AgentCommandKind.AddInstance, PackageFolder)));
        Assert.Contains("was not found", _error.ToString(), StringComparison.Ordinal);

        File.WriteAllText(Path.Combine(PackageFolder, "agent.bin"), "rbm_secret_text");
        Assert.Equal(1, Run(new AgentCommand(AgentCommandKind.AddInstance, PackageFolder)));
        Assert.DoesNotContain("rbm_secret_text", _error.ToString(), StringComparison.Ordinal);
        Assert.Empty(_services.Services);
    }

    [Fact]
    public void RemoveListAndTheBulkVerbs_WorkOnTheInstances()
    {
        WritePackage("bbb222");
        Run(new AgentCommand(AgentCommandKind.AddInstance, PackageFolder));
        WritePackage("ccc333");
        Run(new AgentCommand(AgentCommandKind.AddInstance, PackageFolder));
        _out.GetStringBuilder().Clear();

        Assert.Equal(0, Run(new AgentCommand(AgentCommandKind.ListInstances)));
        Assert.Contains("bbb222", _out.ToString(), StringComparison.Ordinal);
        Assert.Contains("ccc333", _out.ToString(), StringComparison.Ordinal);

        Assert.Equal(0, Run(new AgentCommand(AgentCommandKind.StopInstances)));
        Assert.All(_services.Services.Values, s => Assert.False(s.Running));
        Assert.Equal(0, Run(new AgentCommand(AgentCommandKind.StartInstances)));
        Assert.All(_services.Services.Values, s => Assert.True(s.Running));

        Assert.Equal(0, Run(new AgentCommand(AgentCommandKind.RemoveInstance, "bbb222")));
        Assert.Equal(["RobeemAgent-ccc333"], _services.Services.Keys.ToArray());
        Assert.Equal(1, Run(new AgentCommand(AgentCommandKind.RemoveInstance, "bbb222")));

        Assert.Equal(0, Run(new AgentCommand(AgentCommandKind.RemoveInstances)));
        Assert.Empty(_services.Services);
    }

    [Fact]
    public void AnInstanceThatCannotBeStarted_MakesTheBulkVerbFail_AndSaysWhich()
    {
        WritePackage("bbb222");
        Run(new AgentCommand(AgentCommandKind.AddInstance, PackageFolder));
        _services.FailToStart.Add("RobeemAgent-bbb222");

        Assert.Equal(1, Run(new AgentCommand(AgentCommandKind.StartInstances)));
        Assert.Contains("bbb222", _error.ToString(), StringComparison.Ordinal);
    }

    private int Run(AgentCommand command) => InstanceCommands.Run(
        command,
        Path.Combine(_root, "install"),
        new InstanceInstaller(_services, Path.Combine(_root, "data"), "robeem.Agent.exe", _ => true, restrictAccess: false),
        _out,
        _error);

    private void WritePackage(string key) =>
        File.WriteAllBytes(Path.Combine(PackageFolder, "agent.bin"), AgentConfigProtection.Protect(InstanceInstallerTests.Config(key, key)));

    private void InstallDefault(string key) =>
        File.WriteAllBytes(Path.Combine(_root, "install", "agent.bin"), AgentConfigFile.Seal(InstanceInstallerTests.Config(key, key), toThisComputer: false));
}
