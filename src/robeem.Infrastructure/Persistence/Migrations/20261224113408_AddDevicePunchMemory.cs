using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace robeem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDevicePunchMemory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PunchMemoryDays",
                schema: "Attendance",
                table: "AttendanceDevice",
                type: "integer",
                nullable: false,
                defaultValue: 730);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PunchMemoryDays",
                schema: "Attendance",
                table: "AttendanceDevice");
        }
    }
}
