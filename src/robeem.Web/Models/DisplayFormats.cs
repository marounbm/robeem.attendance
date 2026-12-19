using System.Globalization;
using robeem.Contracts.Attendance;

namespace robeem.Web.Models;

/// <summary>How the screens write times, durations and dates, so every page does it the same way.</summary>
public static class DisplayFormats
{
    /// <summary>Writes a duration as hours and minutes, e.g. <c>9:23</c>.</summary>
    public static string Hours(TimeSpan duration)
    {
        var total = (int)Math.Round(duration.TotalMinutes);
        return $"{total / 60}:{Math.Abs(total % 60):00}";
    }

    /// <summary>
    /// The classes of a day's row in a list of days, so that each sequence of the employee's schedule (a week for the Standard Week) has its own shade and
    /// the next one the other: <c>seq-even</c> or <c>seq-odd</c>, and <c>seq-start</c> too when the row before is the same employee's last day of the
    /// sequence before. A list that is not in date order, or mixes employees, is still shaded by sequence, and gets a line only where it shows a change.
    /// </summary>
    public static string SequenceRow(RecordDayListItem item, RecordDayListItem? previous)
    {
        var shade = item.SequenceNumber % 2 == 0 ? "seq-even" : "seq-odd";
        return previous is not null && previous.EmployeeId == item.EmployeeId && previous.SequenceNumber != item.SequenceNumber ? shade + " seq-start" : shade;
    }

    /// <summary>Writes a number of days of leave: <c>12</c>, <c>12.5</c> or <c>0.38</c>, and <c>—</c> for none set.</summary>
    public static string Days(decimal? days) =>
        days is { } value ? value.ToString("0.##", CultureInfo.InvariantCulture) : "—";

    /// <summary>Writes minutes as hours and minutes, e.g. 83 as <c>1:23</c>.</summary>
    public static string Minutes(int minutes) => Hours(TimeSpan.FromMinutes(minutes));

    /// <summary>Writes minutes as hours and minutes with a sign, for a balance: <c>+1:23</c>, <c>−0:45</c>, <c>0:00</c>.</summary>
    public static string SignedMinutes(int minutes) => minutes switch
    {
        > 0 => "+" + Minutes(minutes),
        < 0 => "−" + Minutes(-minutes),
        _ => Minutes(0),
    };

    public static string Date(DateTime date) => date.ToString("ddd yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Writes a short duration the way a job run needs it: <c>&lt;1 s</c>, <c>12 s</c>, <c>3 min 05 s</c>.</summary>
    public static string Duration(TimeSpan duration) => duration.TotalSeconds < 1
        ? "<1 s"
        : duration.TotalSeconds < 60 ? $"{(int)duration.TotalSeconds} s" : $"{(int)duration.TotalMinutes} min {duration.Seconds:00} s";

    /// <summary>Writes a time with seconds, for jobs that wake every few seconds.</summary>
    public static string DateTimeSeconds(DateTime? time) => time?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "—";

    public static string Time(DateTime? time) => time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "—";

    /// <summary>
    /// Writes a time of day and, when it falls on a later date than <paramref name="from"/>, how many days later: <c>06:31 +1 day</c>.
    /// A check-out after midnight is the same session as the check-in the evening before, and a bare 06:31 hides that.
    /// </summary>
    public static string TimeAfter(DateTime? time, DateTime? from)
    {
        if (time is not { } at)
        {
            return "—";
        }

        var days = from is { } start ? (at.Date - start.Date).Days : 0;
        return days <= 0 ? Time(at) : $"{Time(at)} +{days} day{(days == 1 ? string.Empty : "s")}";
    }

    public static string DateTime(DateTime? time) => time?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Writes an instant in UTC, e.g. <c>2026-10-05 14:03 UTC</c>.</summary>
    public static string Instant(DateTimeOffset instant) => instant.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";

    /// <summary>Writes an instant as the local wall-clock time of this server, with seconds, e.g. <c>2026-10-05 14:03:20</c>; a dash when there is none.</summary>
    public static string InstantLocalSeconds(DateTimeOffset? instant) => instant?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Splits a name such as <c>PendingCorrection</c> into words: <c>Pending correction</c>.</summary>
    public static string Words(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "—";
        }

        var text = System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ").ToLowerInvariant();
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    /// <summary>
    /// What an exception is, in words: a missing punch names the punch; a no-show says nobody punched at all; the order of punches says so; a
    /// long, late or early break says which. A type this does not know is shown by its own name, never as another one.
    /// </summary>
    public static string ExceptionLabel(string? exceptionType, string? missingEventType) => (exceptionType, missingEventType) switch
    {
        (_, { } missing) when missing.Length > 0 => $"Missing {Words(missing).ToLowerInvariant()}",
        ("NoShow", _) => "No punch at all (no-show)",
        ("InvalidSequence", _) => "Wrong order",
        ("ShortHours", _) => "Worked less than scheduled",
        ("LateCheckIn", _) => "Late check-in",
        ("EarlyCheckOut", _) => "Early check-out",
        ("Overtime", _) => "Overtime",
        ("UnscheduledWork", _) => "Work with no scheduled shift",
        _ => Words(exceptionType),
    };

    /// <summary>
    /// The label of a day's status. The engine calls a day <c>PendingReview</c> both when a person must review it and when it is only
    /// waiting for its open exceptions to be settled; only the first is in the approvers' queue, so the second is named for what it waits for.
    /// </summary>
    /// <remarks>
    /// A day whose correction the employee has sent is <c>Pending approval</c> for everyone who sees it (the employee, their manager and HR),
    /// whatever else is open on it, until the approver decides.
    /// </remarks>
    public static string DayStatus(string? status, int exceptionCount, bool pendingApproval = false, bool underTime = false) =>
        pendingApproval
            ? "Pending approval"
            : WaitsForExceptions(status, exceptionCount)
                ? "Open exceptions"
                : IsUnderTimed(status, exceptionCount, underTime)
                    ? "Under timed"
                    : Words(status == "Calculated" ? "Approved" : status);

    /// <summary>The Bootstrap badge colour of a day's status; see <see cref="DayStatus"/>.</summary>
    public static string DayStatusBadge(string? status, int exceptionCount, bool pendingApproval = false, bool underTime = false) =>
        pendingApproval
            ? "warning"
            : WaitsForExceptions(status, exceptionCount)
                ? "info"
                : IsUnderTimed(status, exceptionCount, underTime)
                    ? "primary"
                    : Badge(status == "Calculated" ? "Approved" : status);

    /// <summary>Explains a day's status when the name alone would mislead; null when it needs no explanation.</summary>
    public static string? DayStatusHint(string? status, int exceptionCount, bool pendingApproval = false, bool underTime = false) =>
        pendingApproval
            ? "A correction was sent for this day and waits for the approver's decision (see Approvals)."
            : WaitsForExceptions(status, exceptionCount)
                ? "Not ready for review: its open exceptions come first. Once they are corrected, the day appears in Approvals if it still needs a decision."
                : IsUnderTimed(status, exceptionCount, underTime)
                    ? "Approved, but less was worked than the shift schedules. The time short is in the Under time column; it is not an exception."
                    : null;

    /// <summary>The Bootstrap badge colour of a status name.</summary>
    public static string Badge(string? status) => status switch
    {
        "Approved" or "Applied" or "Closed" or "Healthy" or "Succeeded" or "Active" => "success",
        "Rejected" or "Failed" or "Unhealthy" => "danger",
        "Open" or "PendingReview" or "Pending" or "Degraded" or "Missed" => "warning",
        "PendingCorrection" or "Running" => "info",
        _ => "secondary",
    };

    private static bool WaitsForExceptions(string? status, int exceptionCount) => status == "PendingReview" && exceptionCount > 0;

    /// <summary>A day with nothing left to decide (approved, or calculated with nothing to review) that worked less than the shift schedules.</summary>
    private static bool IsUnderTimed(string? status, int exceptionCount, bool underTime) => underTime && exceptionCount == 0 && status is "Approved" or "Calculated";
}
