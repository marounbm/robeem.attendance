using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SmartEnum = robeem.System.Contract.SmartEnum;

namespace robeem.DataModel
{
    /// <summary>
    /// A correction of a day that its author has not sent yet, kept so they can come back to it. It is not a correction: it asks nothing of an
    /// approver, changes no punch, record or exception, and is replaced or deleted freely (with <see cref="PayCompensationDraft"/>, one of the few
    /// mutable rows of attendance). One per person per employee-day; sending the correction deletes it. The edits are kept as the JSON the Api
    /// received, because a draft may name punches that have changed since and is checked again when it is opened or sent.
    /// </summary>
    [Serializable]
    [Table(nameof(AttendanceCorrectionDraft), Schema = nameof(SmartEnum.Module.Attendance))]
    public class AttendanceCorrectionDraft : Entity, ITenantScoped
    {
        public const int EditsMaxLength = 20000;

        public const int JustificationMaxLength = 1000;

        [Required]
        [MaxLength(ITenantScoped.TenantIdMaxLength)]
        public string TenantId { get; set; } = string.Empty;

        /// <summary>Gets or sets the employee whose day is corrected.</summary>
        [Required]
        public int EmployeeId { get; set; }

        public Profile? Employee { get; set; }

        /// <summary>Gets or sets the attendance date being corrected (a date, without a time).</summary>
        public DateTime AttendanceDate { get; set; }

        /// <summary>Gets or sets who wrote the draft: the authenticated user's employee id. Not a foreign key, the draft is theirs only while it exists.</summary>
        [Required]
        public int SavedById { get; set; }

        public DateTime SavedAt { get; set; }

        [MaxLength(JustificationMaxLength)]
        public string? Justification { get; set; }

        /// <summary>Gets or sets the edits, as a JSON array of the Api's day-correction edits.</summary>
        [Required]
        [MaxLength(EditsMaxLength)]
        public string EditsJson { get; set; } = "[]";

        #region not mapped
        [NotMapped]
        public override string Title => $"Draft correction — {AttendanceDate:yyyy-MM-dd}";
        #endregion
    }
}
