using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using robeem.DataModel;

namespace robeem.Infrastructure.Persistence.Configurations.Attendance;

public sealed class AttendanceDeviceConfiguration : IEntityTypeConfiguration<AttendanceDevice>
{
    public void Configure(EntityTypeBuilder<AttendanceDevice> builder)
    {
        // What the machine puts on each punch; check-in and check-out only unless said otherwise, which is how every device was read before it was a setting.
        builder.Property(d => d.PunchTypes).HasConversion<string>().HasMaxLength(16).HasDefaultValue(PunchTypeSupport.InOut);

        // How far back its agent looks at the machine's punches and remembers them; two years unless said otherwise, 0 for no limit.
        // (Never generated: 0 is a real value, and EF would otherwise read it as "not set" and write the database default instead.)
        builder.Property(d => d.PunchMemoryDays).HasDefaultValue(730).ValueGeneratedNever();

        // Whether its agent could reach it the last time; stored by name like every enum.
        builder.Property(d => d.ConnectionState).HasConversion<string>().HasMaxLength(16).HasDefaultValue(DeviceConnectionState.Unknown);

        // The device type is a catalog row of the prime tenant, referred to by name: there is no foreign key across databases.
        builder.HasIndex(d => d.DeviceTypeName);

        // The connection a device is reached through, when it is not the integration's default. Restrict, like every foreign key.
        builder.HasOne(d => d.Connection).WithMany().HasForeignKey(d => d.ConnectionId).OnDelete(DeleteBehavior.Restrict);

        // Normalization resolves a punch's device by the vendor's id within its integration.
        builder.HasIndex(d => new { d.TenantId, d.IntegrationId, d.ExternalDeviceId }).IsUnique();
    }
}
