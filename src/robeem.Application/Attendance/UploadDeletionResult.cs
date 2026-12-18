namespace robeem.Application.Attendance;

/// <summary>What became of a request to delete an upload. <see cref="PunchesDeleted"/> is 0 unless it was deleted.</summary>
public sealed record UploadDeletionResult(UploadDeletionOutcome Outcome, string? Reason = null, int PunchesDeleted = 0);
