namespace robeem.Agent.Sync;

/// <summary>Why a share could not be opened: one of <c>AgentProtocol.ErrorCodes</c> and the words for the person at the computer.</summary>
public sealed record ShareFailure(string Code, string Message);
