namespace robeem.Application.Attendance;

/// <summary>
/// Deletes a failed or repeated upload together with its punches, but only while none of them was processed. This is the single
/// exception to the immutability of raw attendance (CLAUDE.md §1.2): a punch that was never read is not attendance data, and it would only
/// sit in the upload for ever. Every deletion is audited, and the audit entry stays.
/// </summary>
public interface IUploadDeletionService
{
    Task<UploadDeletionResult> DeleteAsync(int uploadId, CancellationToken cancellationToken);
}
