using robeem.Contracts.Attendance;

namespace robeem.Web.Models;

/// <summary>What the employee fills in on the Correct page: one choice for each punch of the day, the punches they add, and why.</summary>
public sealed class DayCorrectionForm
{
    /// <summary>The choice that leaves a punch as it is.</summary>
    public const string Keep = "";

    public DateTime Date { get; set; }

    /// <summary>Gets or sets the employee whose day it is when the user is correcting it for them (a manager, or HR); null for the user's own day.</summary>
    public int? EmployeeId { get; set; }

    /// <summary>
    /// Gets or sets what the page said would happen to a correction sent for someone else (<see cref="DayCorrectionOutcome"/>), only to word the
    /// message after it is sent. What happens is decided by the Api, never by this.
    /// </summary>
    public string? Outcome { get; set; }

    public string? Justification { get; set; }

    /// <summary>Gets or sets a value indicating whether the page was opened from the day's own page, which is where it returns to.</summary>
    public bool FromDay { get; set; }

    /// <summary>Gets or sets a value indicating whether the page was opened from the employee's own My attendance page, which is where it returns to.</summary>
    public bool FromMine { get; set; }

    /// <summary>Gets or sets the choice for each punch of the day that can be edited.</summary>
    public List<PunchChoice> Punches { get; set; } = [];

    /// <summary>Gets or sets the punches the employee adds. Rows left empty are ignored.</summary>
    public List<AddedPunch> Added { get; set; } = [];

    /// <summary>Gets the form for a day, with every punch left as it is.</summary>
    public static DayCorrectionForm For(DayCorrectionView day) => new()
    {
        Date = day.Date,
        EmployeeId = day.IsOnBehalf ? day.EmployeeId : null,
        Outcome = day.OnBehalfOutcome,
        Punches = day.Punches
            .Where(p => p is { Editable: true, TransactionId: not null } || p.CorrectionId is not null)
            .Select(p => new PunchChoice { TransactionId = p.TransactionId, CorrectionId = p.CorrectionId })
            .ToList(),
    };

    /// <summary>Fills the form with a saved draft: its choices on the punches that are still there, the punches it adds, and its reason.</summary>
    public DayCorrectionForm WithDraft(DayCorrectionDraft draft)
    {
        var chosen = draft.Edits
            .Where(e => e.Action is DayCorrectionRequest.Change or DayCorrectionRequest.Ignore)
            .GroupBy(e => (e.TransactionId, e.CorrectionId))
            .ToDictionary(g => g.Key, g => g.First());
        Punches = Punches
            .Select(p => new PunchChoice
            {
                TransactionId = p.TransactionId,
                CorrectionId = p.CorrectionId,
                Action = chosen.TryGetValue((p.TransactionId, p.CorrectionId), out var edit)
                    ? (edit.Action == DayCorrectionRequest.Ignore ? DayCorrectionRequest.Ignore : edit.EventType)
                    : null,
            })
            .ToList();
        Added = draft.Edits
            .Where(e => e.Action == DayCorrectionRequest.Add)
            .Select(e => new AddedPunch
            {
                EventType = e.EventType,
                Time = e.At is { } at ? TimeOnly.FromDateTime(at) : null,
                AfterMidnight = e.At is { } later && later.Date > Date.Date,
            })
            .ToList();
        Justification = draft.Justification;
        return this;
    }

    /// <summary>Gets what was typed, on the punches of the day as they are now, so the page can be shown again with the same choices.</summary>
    public DayCorrectionForm WithPunchesOf(DayCorrectionView day)
    {
        var chosen = Punches.GroupBy(p => (p.TransactionId, p.CorrectionId)).ToDictionary(g => g.Key, g => g.First().Action);
        return new DayCorrectionForm
        {
            Date = day.Date,
            EmployeeId = EmployeeId,
            Outcome = day.OnBehalfOutcome,
            Justification = Justification,
            FromDay = FromDay,
            FromMine = FromMine,
            Punches = For(day).Punches
                .Select(p => new PunchChoice { TransactionId = p.TransactionId, CorrectionId = p.CorrectionId, Action = chosen.GetValueOrDefault((p.TransactionId, p.CorrectionId)) })
                .ToList(),
            Added = Added,
        };
    }

    /// <summary>
    /// Gets the edits to send. A punch's choice is Ignore or the type to give it. The day of an added punch is the day being corrected, or the day after
    /// when the employee says it was after midnight; the Api refuses any other.
    /// </summary>
    public IReadOnlyList<DayCorrectionEdit> ToEdits()
    {
        var edits = new List<DayCorrectionEdit>();
        foreach (var punch in Punches.Where(p => !string.IsNullOrEmpty(p.Action)))
        {
            edits.Add(punch.Action == DayCorrectionRequest.Ignore
                ? new DayCorrectionEdit { Action = DayCorrectionRequest.Ignore, TransactionId = punch.TransactionId, CorrectionId = punch.CorrectionId }
                : new DayCorrectionEdit { Action = DayCorrectionRequest.Change, TransactionId = punch.TransactionId, EventType = punch.Action });
        }

        foreach (var added in Added.Where(a => a.Time is not null || !string.IsNullOrEmpty(a.EventType)))
        {
            edits.Add(new DayCorrectionEdit
            {
                Action = DayCorrectionRequest.Add,
                EventType = added.EventType,
                At = added.Time is { } time ? Date.Date.AddDays(added.AfterMidnight ? 1 : 0).Add(time.ToTimeSpan()) : null,
            });
        }

        return edits;
    }
}
