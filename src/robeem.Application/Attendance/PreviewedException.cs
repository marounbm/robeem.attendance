using robeem.DataModel;

namespace robeem.Application.Attendance;

/// <summary>An exception a day would raise, as found by <see cref="IAttendanceProcessingEngine.PreviewExceptionsAsync"/>. Nothing of it is stored.</summary>
/// <param name="Type">What kind of exception it is.</param>
/// <param name="ShiftId">The scheduled shift it belongs to; null for work outside a shift.</param>
/// <param name="MissingEventType">The punch it says is missing, for a missing-punch exception.</param>
/// <param name="RelatedNormalizedTransactionId">The punch it is tied to, when it is tied to one.</param>
/// <param name="Description">What is wrong, in words.</param>
public sealed record PreviewedException(AttendanceExceptionType Type, int? ShiftId, NormalizedEventType? MissingEventType, int? RelatedNormalizedTransactionId, string Description);
