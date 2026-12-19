namespace robeem.Application.Attendance;

/// <summary>The sign-in to the network share a folder device lives on, as the platform puts it in the agent's sealed configuration. Never logged or audited.</summary>
public sealed record AgentShareSecret(string ExternalDeviceId, string UserName, string Password)
{
    /// <summary>Hides the password from anything that prints the record.</summary>
    public override string ToString() => $"AgentShareSecret {{ ExternalDeviceId = {ExternalDeviceId}, UserName = {UserName}, Password = *** }}";
}
