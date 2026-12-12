namespace robeem.Agent.Sync;

/// <summary>What one round of reading did: how many machines or folders it looked at, what it took and what could not be done.</summary>
/// <param name="Sources">How many machines or folders were looked at.</param>
/// <param name="Punches">How many punches were taken from machines, or found in the files sent.</param>
/// <param name="Files">How many exported files were sent to the server.</param>
/// <param name="Failed">How many machines or folders could not be read, or could not be sent to the server.</param>
public readonly record struct RoundResult(int Sources, int Punches, int Files, int Failed)
{
    public static RoundResult operator +(RoundResult a, RoundResult b) =>
        new(a.Sources + b.Sources, a.Punches + b.Punches, a.Files + b.Files, a.Failed + b.Failed);
}
