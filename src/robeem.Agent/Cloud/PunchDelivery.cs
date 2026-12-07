namespace robeem.Agent.Cloud;

/// <summary>What happened to a batch sent to the server.</summary>
public enum PunchDelivery
{
    /// <summary>The server stored it: it can be forgotten.</summary>
    Delivered,

    /// <summary>The server could not be asked, or was not able to take it now: try again later.</summary>
    Retry,

    /// <summary>The server will never take it as it is: set it aside.</summary>
    Refused,
}
