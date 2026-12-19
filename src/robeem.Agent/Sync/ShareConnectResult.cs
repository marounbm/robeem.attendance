namespace robeem.Agent.Sync;

/// <summary>The outcome of a sign-in, and the operating system's error number, kept for the log only.</summary>
public readonly record struct ShareConnectResult(ShareConnectOutcome Outcome, int Code = 0);
