using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using robeem.DataModel;

namespace robeem.Infrastructure.Persistence.Configurations.Attendance;

public sealed class AttendanceAgentConfiguration : IEntityTypeConfiguration<AttendanceAgent>
{
    public void Configure(EntityTypeBuilder<AttendanceAgent> builder)
    {
        // A connection names its agent by this key, and the agent presents it with its token.
        builder.HasIndex(a => new { a.TenantId, a.AgentKey }).IsUnique();
        builder.HasIndex(a => new { a.TenantId, a.Name }).IsUnique();
    }
}
