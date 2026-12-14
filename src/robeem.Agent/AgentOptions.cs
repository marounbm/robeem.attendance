namespace robeem.Agent;

/// <summary>
/// What the downloaded package configures (<c>agent.bin</c>, section <c>Agent</c>): which server and tenant to call, and who this agent is.
/// </summary>
public sealed class AgentOptions
{
    public const string SectionName = "Agent";

    /// <summary>Gets or sets the address of the Api, e.g. <c>https://attendance.example.com</c>.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    public string TenantId { get; set; } = string.Empty;

    public string AgentKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the key of the additional instance this process runs (<c>--instance</c>); empty for the default agent, the one the installer made.</summary>
    public string Instance { get; set; } = string.Empty;

    /// <summary>Gets or sets the agent's token. Never logged.</summary>
    public string Token { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the folder for the agent's queue, state and cached configuration. Empty: <see cref="DefaultDataFolder"/>.</summary>
    public string DataFolder { get; set; } = string.Empty;

    /// <summary>Gets or sets the port of the status page, served on the loopback address only.</summary>
    public int StatusPort { get; set; } = 5199;

    /// <summary>Gets or sets how many days back the first read of a machine goes. 0: everything the machine holds.</summary>
    public int InitialLookbackDays { get; set; } = 90;

    /// <summary>Gets or sets how long to wait for a machine before giving up on it, in seconds.</summary>
    public int DeviceTimeoutSeconds { get; set; } = 15;

    /// <summary>Gets or sets how long a file in a watched folder must have been left alone before it is sent, so that one still being written is not.</summary>
    public int FolderSettleSeconds { get; set; } = 5;

    /// <summary>The folder the agent keeps its queue, state and logs in when none is configured: <c>%ProgramData%\robeem Agent</c> on Windows.</summary>
    public static string DefaultDataFolder()
    {
        if (OperatingSystem.IsMacOS())
        {
            return "/Library/Application Support/robeem Agent";
        }

        // Linux and other Unix: a service's state lives under /var/lib. Windows: ProgramData.
        return OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "robeem Agent")
            : "/var/lib/robeem-agent";
    }

    /// <summary>The problems with the configuration, empty when it can be used.</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            problems.Add("Agent:BaseUrl must be the absolute http(s) address of the server.");
        }

        if (string.IsNullOrWhiteSpace(TenantId))
        {
            problems.Add("Agent:TenantId is missing.");
        }

        if (string.IsNullOrWhiteSpace(Token))
        {
            problems.Add("Agent:Token is missing.");
        }

        if (StatusPort is < 1 or > 65535)
        {
            problems.Add("Agent:StatusPort must be a port from 1 to 65535.");
        }

        return problems;
    }

    /// <summary>The folder state is kept in.</summary>
    public string ResolveDataFolder() => string.IsNullOrWhiteSpace(DataFolder) ? DefaultDataFolder() : DataFolder;
}
