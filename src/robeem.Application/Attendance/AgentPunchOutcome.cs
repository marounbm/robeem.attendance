namespace robeem.Application.Attendance;

public enum AgentPunchOutcome
{
    Accepted,

    /// <summary>The device is not one of the agent's.</summary>
    UnknownDevice,

    /// <summary>The batch was refused: too many punches, or none could be stored.</summary>
    Rejected,
}
