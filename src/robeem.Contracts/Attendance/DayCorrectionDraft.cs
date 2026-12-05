namespace robeem.Contracts.Attendance;

/// <summary>
/// A correction of a day that its author has saved without sending. It asks nothing of an approver. It can be sent only when it would not
/// raise a new exception on the day: <see cref="CannotSendReason"/> says why not.
/// </summary>
public sealed class DayCorrectionDraft
{
    public string Justification { get; init; } = string.Empty;

    public IReadOnlyList<DayCorrectionEdit> Edits { get; init; } = Array.Empty<DayCorrectionEdit>();

    public DateTime SavedAt { get; init; }

    /// <summary>Gets a value indicating whether the draft could be sent now.</summary>
    public bool CanSend { get; init; }

    /// <summary>Gets why the draft can't be sent as it is (a new exception it would raise, a punch that changed, ...); null when it can.</summary>
    public string? CannotSendReason { get; init; }
}
