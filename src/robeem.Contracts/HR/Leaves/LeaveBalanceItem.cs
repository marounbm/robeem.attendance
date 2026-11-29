namespace robeem.Contracts.HR.Leaves;

/// <summary>One employee's leave in a working year (January to December): what is allowed, what was taken and what is left.</summary>
public sealed class LeaveBalanceItem
{
    /// <summary>The hours that make one working day, to turn a part-day leave into days.</summary>
    public const double HoursPerDay = 8;

    public int EmployeeId { get; init; }

    public string EmployeeNumber { get; init; } = string.Empty;

    public string EmployeeName { get; init; } = string.Empty;

    public string? Department { get; init; }

    public bool IsActive { get; init; }

    /// <summary>Gets the working year, as its calendar year.</summary>
    public int Year { get; init; }

    /// <summary>Gets the days of annual leave the employee is allowed in the year; null when HR has not set it.</summary>
    public decimal? AllowedDays { get; init; }

    /// <summary>Gets the days of annual leave taken in the year (working days; public holidays and days off are not counted).</summary>
    public decimal TakenDays { get; init; }

    /// <summary>Gets the days left of the allowance (allowed minus taken, negative when over); null when no allowance is set.</summary>
    public decimal? RemainingDays { get; init; }

    /// <summary>Gets the days of other leave (sick, unpaid, other) in the year, which are not taken from the allowance.</summary>
    public decimal OtherLeaveDays { get; init; }
}
