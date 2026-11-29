using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using robeem.DataModel;

namespace robeem.Infrastructure.Persistence.Configurations.Attendance;

public sealed class PayCompensationDraftConfiguration : IEntityTypeConfiguration<PayCompensationDraft>
{
    public void Configure(EntityTypeBuilder<PayCompensationDraft> builder)
    {
        builder.Property(d => d.LineKind).HasConversion<string>().HasMaxLength(32);
        builder.HasOne(d => d.Employee).WithMany().HasForeignKey(d => d.EmployeeId);

        // One draft per line: saving the draft again replaces it.
        builder.HasIndex(d => new { d.TenantId, d.EmployeeId, d.AttendanceDate, d.LineKind }).IsUnique();
    }
}
