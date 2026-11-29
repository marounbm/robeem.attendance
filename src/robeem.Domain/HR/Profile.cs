using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SmartEnum = robeem.System.Contract.SmartEnum;

namespace robeem.DataModel
{
    /// <summary>
    /// A person employed by the tenant. Other entities reference it by role, e.g.
    /// <c>EmployeeId</c> / <c>Employee</c> on <see cref="TimeScheduleEmployee"/>.
    /// </summary>
    [Serializable]
    [Table(nameof(Profile), Schema = nameof(SmartEnum.Module.HR))]
    public class Profile : Entity, ITenantScoped, ISeedData
    {
        [Required]
        [MaxLength(ITenantScoped.TenantIdMaxLength)]
        public string TenantId { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string EmployeeNumber { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string FirstName { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string LastName { get; set; } = string.Empty;

        [MaxLength(255)]
        public string? Email { get; set; }

        [MaxLength(50)]
        public string? Phone { get; set; }

        [MaxLength(100)]
        public string? Department { get; set; }

        [MaxLength(100)]
        public string? JobTitle { get; set; }

        [Required]
        public DateTime HireDate { get; set; } = DateTime.Today;

        public DateTime? TerminationDate { get; set; }

        public bool IsActive { get; set; } = true;

        /// <summary>Gets or sets how the employee is paid: by the schedule, or by the hours worked (wages), which are never compared with a schedule.</summary>
        public PayBasis PayBasis { get; set; } = PayBasis.Scheduled;

        /// <summary>
        /// Gets or sets the days of annual leave the employee is allowed in a working year (January to December); null when HR has not set it.
        /// Only leaves of type Annual are taken from it. Halves are allowed.
        /// </summary>
        public decimal? AnnualLeaveDays { get; set; }

        /// <summary>
        /// Gets or sets the employee's manager (another <see cref="Profile"/>); null when they have
        /// none. A manager decides the attendance corrections of their direct reports; for an
        /// employee with no manager, or an inactive one, HR decides.
        /// </summary>
        public int? ManagerId { get; set; }

        public Profile? Manager { get; set; }

        #region not mapped
        [NotMapped]
        public string FullName => $"{FirstName} {LastName}".Trim();
        #endregion
    }
}
