using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SmartEnum = robeem.System.Contract.SmartEnum;

namespace robeem.DataModel
{
    /// <summary>
    /// A payroll administrator's unfinished choice for one line of an employee's compensation report, saved as a draft. Unlike a
    /// <see cref="PayCompensationDecision"/> it is not a decision: it changes nothing in the report's totals, adds no leave and is replaced or
    /// deleted freely (it is the one mutable row of the compensation report). Approving the lines makes them decisions and removes the drafts.
    /// </summary>
    [Serializable]
    [Table(nameof(PayCompensationDraft), Schema = nameof(SmartEnum.Module.Attendance))]
    public class PayCompensationDraft : Entity, ITenantScoped
    {
        [Required]
        [MaxLength(ITenantScoped.TenantIdMaxLength)]
        public string TenantId { get; set; } = string.Empty;

        [Required]
        public int EmployeeId { get; set; }

        public Profile? Employee { get; set; }

        /// <summary>Gets or sets the attendance date of the line (a date, without a time).</summary>
        public DateTime AttendanceDate { get; set; }

        public CompensationLineKind LineKind { get; set; }

        /// <summary>Gets or sets the choice as the report offers it: Ignore, Overtime, PaidLeave, SickLeave or UnpaidLeave.</summary>
        [Required]
        [MaxLength(32)]
        public string Choice { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Note { get; set; }

        /// <summary>Gets or sets who saved the draft: the authenticated payroll administrator's employee id.</summary>
        [Required]
        public int SavedById { get; set; }

        public DateTime SavedAt { get; set; }

        #region not mapped
        [NotMapped]
        public override string Title => $"{LineKind} {Choice} — {AttendanceDate:yyyy-MM-dd}";
        #endregion
    }
}
