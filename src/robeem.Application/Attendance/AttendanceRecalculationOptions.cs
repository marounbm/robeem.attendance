namespace robeem.Application.Attendance;

/// <summary>Settings of the job that calculates all the attendance not yet closed in payroll again. Bound by the host from <see cref="SectionName"/>.</summary>
public sealed class AttendanceRecalculationOptions
{
    public const string SectionName = "Attendance:Recalculation";

    /// <summary>Gets or sets a value indicating whether the job runs at all.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the schedule of the job, as a cron expression in server local time. Default: 05:00 every night, after the look-back and the search for missing days.</summary>
    public string Cron { get; set; } = "0 5 * * *";

    /// <summary>Gets or sets the most employee-days calculated before the job looks at where to carry on from; a run goes on until every open day is done.</summary>
    public int ChunkDays { get; set; } = 2000;

    /// <summary>Gets <see cref="ChunkDays"/> kept at 1 or more.</summary>
    public int EffectiveChunkDays => Math.Max(1, ChunkDays);
}
