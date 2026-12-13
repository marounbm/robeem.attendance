namespace robeem.Agent.Sync;

/// <summary>
/// What one call to the server (its configuration, then the heartbeat) came to, for the status page's <i>Connect now</i>: when, whether it
/// worked, how long it took and, when it did not, why in words a person can act on. Holds no token.
/// </summary>
/// <param name="At">When the attempt ended.</param>
/// <param name="Succeeded">Whether the server gave the configuration and accepted the heartbeat.</param>
/// <param name="Problem">Why it failed; empty when it did not.</param>
/// <param name="Elapsed">How long the attempt took.</param>
/// <param name="Devices">How many machines and folders the server's configuration named; 0 when it failed.</param>
public sealed record ConnectionAttempt(DateTimeOffset At, bool Succeeded, string Problem, TimeSpan Elapsed, int Devices);
