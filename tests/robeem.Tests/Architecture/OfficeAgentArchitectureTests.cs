using System.Reflection;
using robeem.Agent.Drivers.ZkTeco;

namespace robeem.Tests.Architecture;

/// <summary>What the office agent may depend on, and what it must never be able to do to a machine.</summary>
public sealed class OfficeAgentArchitectureTests
{
    [Fact]
    public void TheAgent_ReferencesOnlyTheSharedContracts_NeverTheServersInternals()
    {
        var robeem = typeof(ZkTecoDriver).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(name => name.StartsWith("robeem.", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(["robeem.Contracts"], robeem);
    }

    [Fact]
    public void TheZkTecoProtocol_HasNoCommandThatClearsOrChangesAMachine()
    {
        // A machine keeps its log as the second copy of what the agent has sent: the agent only reads. Disabling the machine for the
        // moment of a read is the one thing it sets, and it always enables it again.
        var commands = typeof(ZkProtocol).GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(f => f.Name.StartsWith("Cmd", StringComparison.Ordinal))
            .Select(f => f.Name)
            .ToList();

        Assert.DoesNotContain(commands, name => name.Contains("Clear", StringComparison.Ordinal) || name.Contains("Delete", StringComparison.Ordinal) || name.Contains("Restart", StringComparison.Ordinal) || name.Contains("SetTime", StringComparison.Ordinal) || name.Contains("UserWrite", StringComparison.Ordinal));
        Assert.Contains("CmdDisableDevice", commands);
        Assert.Contains("CmdEnableDevice", commands);
    }
}
