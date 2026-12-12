using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SmartEnum = robeem.System.Contract.SmartEnum;

namespace robeem.DataModel
{
    /// <summary>
    /// A robeem agent installed in a customer's office. It reaches the punch machines on the office network, which the cloud cannot,
    /// and pushes what they hold over outbound HTTPS (study §12.5). A connection with the device SDK transport names its agent by
    /// <see cref="AgentKey"/>.
    /// </summary>
    /// <remarks>
    /// Only the SHA-256 of the agent's token is stored. The token itself exists once, inside the package the administrator downloads,
    /// so it can't be read back from the database (study §16.4).
    /// </remarks>
    [Serializable]
    [Table(nameof(AttendanceAgent), Schema = nameof(SmartEnum.Module.Attendance))]
    public class AttendanceAgent : Entity, ITenantScoped
    {
        [Required]
        [MaxLength(ITenantScoped.TenantIdMaxLength)]
        public string TenantId { get; set; } = string.Empty;

        [Required]
        [MaxLength(255)]
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the public id of the agent, the part of its token before the secret. Unique per tenant; never changes.</summary>
        [Required]
        [MaxLength(40)]
        public string AgentKey { get; set; } = string.Empty;

        /// <summary>Gets or sets the SHA-256 of the agent's token, in lower-case hex. Empty until a package has been made.</summary>
        [Required]
        [MaxLength(64)]
        public string TokenHash { get; set; } = string.Empty;

        public DateTime? TokenIssuedAt { get; set; }

        public bool IsActive { get; set; } = true;

        /// <summary>Gets or sets when the agent last called the server (a heartbeat or a push).</summary>
        public DateTime? LastSeenAt { get; set; }

        [MaxLength(50)]
        public string AgentVersion { get; set; } = string.Empty;

        /// <summary>Gets or sets the name of the computer the agent runs on, as it reported it.</summary>
        [MaxLength(100)]
        public string MachineName { get; set; } = string.Empty;

        [MaxLength(64)]
        public string LastRemoteAddress { get; set; } = string.Empty;

        /// <summary>Gets or sets the runtime the agent reported, as a .NET runtime identifier (<c>win-x64</c>, <c>linux-arm64</c>, ...).</summary>
        [MaxLength(30)]
        public string Platform { get; set; } = string.Empty;

        /// <summary>Gets or sets when the agent said it will next read its machines and folders (an instant, stored in UTC).</summary>
        public DateTimeOffset? NextExtractionAt { get; set; }

        /// <summary>Gets or sets the number of the last <i>Sync now</i> asked for. It only grows; 0 means none was asked.</summary>
        public int SyncRequestId { get; set; }

        public DateTime? SyncRequestedAt { get; set; }

        /// <summary>Gets or sets the name of the person who asked for the last <i>Sync now</i>.</summary>
        [MaxLength(255)]
        public string SyncRequestedBy { get; set; } = string.Empty;

        /// <summary>Gets or sets the number of the last <i>Sync now</i> the agent reported done. A request waits while this is below <see cref="SyncRequestId"/>.</summary>
        public int SyncCompletedId { get; set; }

        public DateTime? SyncCompletedAt { get; set; }

        /// <summary>Gets or sets what the agent said it took and sent for the last <i>Sync now</i>.</summary>
        [MaxLength(500)]
        public string SyncSummary { get; set; } = string.Empty;

        #region not mapped
        [NotMapped]
        public override string Title => Name;
        #endregion
    }
}
