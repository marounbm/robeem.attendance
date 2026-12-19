namespace robeem.Application.Attendance;

public enum UploadDeletionOutcome
{
    Deleted,
    NotFound,

    /// <summary>The upload exists but may not be deleted; <see cref="UploadDeletionResult.Reason"/> says why.</summary>
    NotAllowed,
}
