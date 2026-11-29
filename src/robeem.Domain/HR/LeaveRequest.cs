using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SmartEnum = robeem.System.Contract.SmartEnum;

namespace robeem.DataModel
{
    /// <summary>
    /// An employee's request for a leave, which their manager (or HR) approves or rejects. Approving adds an <see cref="EmployeeLeave"/>; HR still
    /// saves a leave of its own already approved, with no request. Once decided, a request is history and is never changed.
    /// </summary>
    [Serializable]
    [Table(nameof(LeaveRequest), Schema = nameof(SmartEnum.Module.HR))]
    public class LeaveRequest : Entity, ITenantScoped
    {
        [Required]
        [MaxLength(ITenantScoped.TenantIdMaxLength)]
        public string TenantId { get; set; } = string.Empty;

        /// <summary>Gets or sets the employee who asks, and who the leave would be for.</summary>
        [Required]
        public int EmployeeId { get; set; }

        public Profile? Employee { get; set; }

        public LeaveType LeaveType { get; set; }

        /// <summary>Gets or sets the first day (a date, without a time).</summary>
        public DateTime StartDate { get; set; }

        /// <summary>Gets or sets the last day, inclusive (a date, without a time).</summary>
        public DateTime EndDate { get; set; }

        /// <summary>Gets or sets a value indicating whether the leave covers only part of <see cref="StartDate"/>.</summary>
        public bool IsPartDay { get; set; }

        [MaxLength(5)]
        public string StartTime { get; set; } = string.Empty;

        [MaxLength(5)]
        public string EndTime { get; set; } = string.Empty;

        /// <summary>Gets or sets what the employee says about it.</summary>
        [MaxLength(500)]
        public string? Notes { get; set; }

        /// <summary>Gets or sets who entered the request for the employee (a manager, or HR), as it was when they did; null when the employee asked for themselves.</summary>
        [MaxLength(255)]
        public string? RequestedByName { get; set; }

        public LeaveRequestStatus Status { get; set; } = LeaveRequestStatus.Pending;

        /// <summary>Gets or sets who decided it (an employee id); null while pending, or when HR without an employee decided. Not a foreign key: a request outlives the employee who decided it.</summary>
        public int? DecidedById { get; set; }

        /// <summary>Gets or sets the name of whoever decided it, as it was when they did.</summary>
        [MaxLength(255)]
        public string? DecidedByName { get; set; }

        public DateTime? DecidedOn { get; set; }

        /// <summary>Gets or sets what the approver said.</summary>
        [MaxLength(500)]
        public string? DecisionNote { get; set; }

        /// <summary>Gets or sets the leave an approval added (an id, not a foreign key: HR may remove that leave later).</summary>
        public int? LeaveId { get; set; }

        #region not mapped
        [NotMapped]
        public override string Title => IsPartDay
            ? $"{LeaveType} — {StartDate:yyyy-MM-dd} {StartTime}–{EndTime}"
            : $"{LeaveType} — {StartDate:yyyy-MM-dd}{(EndDate.Date == StartDate.Date ? string.Empty : $" – {EndDate:yyyy-MM-dd}")}";
        #endregion
    }
}
