namespace robeem.Tests.OfficeAgent;

/// <summary>A fact that is skipped, with the reason, when no ZKTeco machine or simulator is configured.</summary>
public sealed class ZkMachineFactAttribute : FactAttribute
{
    public const string Variable = "ROBEEM_TEST_ZK";

    public ZkMachineFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
        {
            Skip = $"Set {Variable} to host:port of a ZKTeco machine or the simulator (for example localhost:4370) to run this.";
        }
    }
}
