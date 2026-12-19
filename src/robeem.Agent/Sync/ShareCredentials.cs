namespace robeem.Agent.Sync;

/// <summary>The user name and password the agent signs in to a network share with. Read from <c>devices.local.json</c>; never logged and never sent to the server.</summary>
public sealed record ShareCredentials(string UserName, string Password)
{
    /// <summary>Hides the password from anything that prints the record (a log line, a test failure, a debugger).</summary>
    public override string ToString() => $"ShareCredentials {{ UserName = {UserName}, Password = *** }}";
}
