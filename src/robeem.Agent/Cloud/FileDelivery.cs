namespace robeem.Agent.Cloud;

/// <summary>What the server did with a file sent to it.</summary>
/// <param name="Outcome">Delivered, to be tried again later, or refused for good.</param>
/// <param name="Records">How many punches the server stored from the file, when it was delivered.</param>
/// <param name="Message">Why the server refused the file, in its own words; empty otherwise.</param>
public sealed record FileDelivery(PunchDelivery Outcome, int Records = 0, string Message = "");
