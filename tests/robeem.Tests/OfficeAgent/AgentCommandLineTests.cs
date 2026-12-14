using robeem.Agent;

namespace robeem.Tests.OfficeAgent;

/// <summary>The command line: no arguments means the agent runs, exactly as before; a verb that is not exactly one is refused, never run.</summary>
public sealed class AgentCommandLineTests
{
    [Fact]
    public void NoArguments_RunTheDefaultAgent()
    {
        var command = AgentCommandLine.Parse([]);

        Assert.Equal(AgentCommandKind.Run, command.Kind);
        Assert.Null(command.Instance);
    }

    [Fact]
    public void AnInstanceKey_RunsThatInstance()
    {
        var command = AgentCommandLine.Parse(["--instance", "0123456789ab"]);

        Assert.Equal((AgentCommandKind.Run, "0123456789ab"), (command.Kind, command.Instance));
    }

    [Fact]
    public void TheInstallersVerbs_AreRecognised()
    {
        Assert.Equal((AgentCommandKind.ImportConfigBeside, @"C:\x\a.msi"), Pair(AgentCommandLine.Parse(["--import-config-beside", @"C:\x\a.msi"])));
        Assert.Equal((AgentCommandKind.AddInstance, @"D:\pkg"), Pair(AgentCommandLine.Parse(["--add-instance", @"D:\pkg"])));
        Assert.Equal((AgentCommandKind.RemoveInstance, "abc"), Pair(AgentCommandLine.Parse(["--remove-instance", "abc"])));
        Assert.Equal(AgentCommandKind.ListInstances, AgentCommandLine.Parse(["--list-instances"]).Kind);
        Assert.Equal(AgentCommandKind.StopInstances, AgentCommandLine.Parse(["--stop-instances"]).Kind);
        Assert.Equal(AgentCommandKind.StartInstances, AgentCommandLine.Parse(["--start-instances"]).Kind);
        Assert.Equal(AgentCommandKind.RemoveInstances, AgentCommandLine.Parse(["--remove-instances"]).Kind);
    }

    [Theory]
    [InlineData("--instance")]
    [InlineData("--instance", "a", "b")]
    [InlineData("--instance", "BAD")]
    [InlineData("--instance", "..")]
    [InlineData("--add-instance")]
    [InlineData("--remove-instance")]
    [InlineData("--remove-instance", "a/b")]
    [InlineData("--import-config-beside")]
    [InlineData("--list-instances", "extra")]
    [InlineData("--stop-instances", "extra")]
    [InlineData("--stop-instance")]
    [InlineData("--import-config")]
    public void ABadOrMistypedVerb_IsInvalid_AndNeverFallsThroughToRunningTheService(params string[] args)
    {
        var command = AgentCommandLine.Parse(args);

        Assert.Equal(AgentCommandKind.Invalid, command.Kind);
        Assert.False(string.IsNullOrEmpty(command.Problem));
    }

    [Fact]
    public void AnArgumentOfTheHostItself_IsLeftToTheHost() =>
        Assert.Equal(AgentCommandKind.Run, AgentCommandLine.Parse(["--urls", "http://localhost:1"]).Kind);

    private static (AgentCommandKind Kind, string? Argument) Pair(AgentCommand command) => (command.Kind, command.Argument);
}
