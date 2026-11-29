using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using robeem.DataModel;

namespace robeem.Infrastructure.Persistence.Configurations.HR;

public sealed class ProfileConfiguration : IEntityTypeConfiguration<Profile>
{
    public void Configure(EntityTypeBuilder<Profile> builder)
    {
        builder.HasIndex(p => new { p.TenantId, p.EmployeeNumber }).IsUnique();
        builder.HasIndex(p => new { p.LastName, p.FirstName });
        builder.Property(p => p.PayBasis).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.AnnualLeaveDays).HasPrecision(5, 1);

        // A manager is another employee. The foreign key restricts deletes, like every other.
        builder.HasOne(p => p.Manager).WithMany().HasForeignKey(p => p.ManagerId);
        builder.HasIndex(p => new { p.TenantId, p.ManagerId });
    }
}
