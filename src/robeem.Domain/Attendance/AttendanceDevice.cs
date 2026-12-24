using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SmartEnum = robeem.System.Contract.SmartEnum;

namespace robeem.DataModel
{
    /// <summary>
    /// A physical or logical punch device, reached through an <see cref="AttendanceIntegration"/>
    /// (study §13.2).
    /// </summary>
    [Serializable]
    [Table(nameof(AttendanceDevice), Schema = nameof(SmartEnum.Module.Attendance))]
    public class AttendanceDevice : Entity, ISeedData, ITenantScoped
    {
        [Required]
        [MaxLength(ITenantScoped.TenantIdMaxLength)]
        public string TenantId { get; set; } = string.Empty;

        [Required]
        public int IntegrationId { get; set; }

        public AttendanceIntegration? Integration { get; set; }

        /// <summary>Gets or sets the device id as the vendor reports it. Unique per integration.</summary>
        [Required]
        [MaxLength(100)]
        public string ExternalDeviceId { get; set; } = string.Empty;

        [Required]
        [MaxLength(255)]
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the connection this device is reached through. Null: the integration's default connection. When set,
        /// it is one of the same integration's connections.
        /// </summary>
        public int? ConnectionId { get; set; }

        public AttendanceConnection? Connection { get; set; }

        /// <summary>
        /// Gets or sets the name of the device's type (<see cref="AttendanceDeviceType.Name"/>, in the prime tenant's catalog). Null only
        /// for a device that was saved with no type before types were a table.
        /// </summary>
        [MaxLength(100)]
        public string? DeviceTypeName { get; set; }

        /// <summary>Gets or sets the machine model, e.g. <c>U350</c>. Empty when not recorded.</summary>
        [MaxLength(100)]
        public string Model { get; set; } = string.Empty;

        /// <summary>Gets or sets the version of the vendor's attendance software that collects from the device. Empty when not recorded.</summary>
        [MaxLength(100)]
        public string SoftwareVersion { get; set; } = string.Empty;

        /// <summary>Gets or sets the version of the vendor SDK that software uses to talk to the device. Empty when not recorded.</summary>
        [MaxLength(50)]
        public string SdkVersion { get; set; } = string.Empty;

        /// <summary>Gets or sets the IANA time zone the device's local punch times are in, e.g. <c>Asia/Beirut</c>.</summary>
        [Required]
        [MaxLength(64)]
        public string TimeZoneId { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets what the machine puts on each punch: check-in and check-out only (the default), those and the break types, or no types
        /// at all. How its punches are read follows from it: see <see cref="PunchTypeSupport"/>.
        /// </summary>
        public PunchTypeSupport PunchTypes { get; set; } = PunchTypeSupport.InOut;

        /// <summary>
        /// Gets or sets how many days of the machine's punches its agent looks back over and remembers, for a machine an agent reads: a punch
        /// older than this is not taken, and one taken within it is never taken twice. 0 means no limit. The default is two years.
        /// </summary>
        public int PunchMemoryDays { get; set; } = 730;

        /// <summary>Gets or sets when the device was last reached (by its agent, or by a sync). Null: never.</summary>
        public DateTime? LastSeenAt { get; set; }

        /// <summary>Gets or sets the network address an agent reaches the device at (a host name or an IP address), as seen from the agent's network. Empty for a device that is not reached by an agent.</summary>
        [MaxLength(255)]
        public string Host { get; set; } = string.Empty;

        /// <summary>Gets or sets the TCP port an agent reaches the device at. Null: the driver's usual port.</summary>
        public int? Port { get; set; }

        /// <summary>Gets or sets whether the agent could reach the device the last time it tried.</summary>
        public DeviceConnectionState ConnectionState { get; set; } = DeviceConnectionState.Unknown;

        /// <summary>Gets or sets why the device could not be reached, in words the server chose from a fixed list. Empty while it can be.</summary>
        [MaxLength(200)]
        public string LastError { get; set; } = string.Empty;

        /// <summary>Gets or sets when punches were last taken from the device.</summary>
        public DateTime? LastExtractionAt { get; set; }

        /// <summary>Gets or sets how many punches the last extraction took from the device.</summary>
        public int LastExtractionCount { get; set; }

        /// <summary>Gets or sets how many punches have been taken from the device in all.</summary>
        public long TotalExtractedCount { get; set; }

        #region not mapped
        [NotMapped]
        public override string Title => Name;
        #endregion
    }
}
