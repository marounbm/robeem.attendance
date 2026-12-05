using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using robeem.DataModel;

namespace robeem.Infrastructure.Persistence.Configurations.Attendance;

public sealed class AttendanceCorrectionDraftConfiguration : IEntityTypeConfiguration<AttendanceCorrectionDraft>
{
    public void Configure(EntityTypeBuilder<AttendanceCorrectionDraft> builder)
    {
        builder.HasOne(d => d.Employee).WithMany().HasForeignKey(d => d.EmployeeId);

        // One draft per person per day: saving it again replaces it.
        builder.HasIndex(d => new { d.TenantId, d.EmployeeId, d.AttendanceDate, d.SavedById }).IsUnique();
    }
}
