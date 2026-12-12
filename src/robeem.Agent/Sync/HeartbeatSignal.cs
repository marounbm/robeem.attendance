namespace robeem.Agent.Sync;

/// <summary>Wakes the heartbeat, so that what the agent has to tell the server (a finished <i>Sync now</i>) is told at once.</summary>
public sealed class HeartbeatSignal : WakeSignal
{
}
