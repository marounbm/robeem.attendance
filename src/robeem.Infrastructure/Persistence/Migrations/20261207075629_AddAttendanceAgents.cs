using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace robeem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAttendanceAgents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ConnectionState",
                schema: "Attendance",
                table: "AttendanceDevice",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Unknown");

            migrationBuilder.AddColumn<string>(
                name: "Host",
                schema: "Attendance",
                table: "AttendanceDevice",
                type: "character varying(255)",
                maxLength: 255,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "LastError",
                schema: "Attendance",
                table: "AttendanceDevice",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastExtractionAt",
                schema: "Attendance",
                table: "AttendanceDevice",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LastExtractionCount",
                schema: "Attendance",
                table: "AttendanceDevice",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Port",
                schema: "Attendance",
                table: "AttendanceDevice",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "TotalExtractedCount",
                schema: "Attendance",
                table: "AttendanceDevice",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "AttendanceAgent",
                schema: "Attendance",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    AgentKey = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TokenIssuedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    AgentVersion = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    MachineName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    LastRemoteAddress = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: false),
                    ModifiedOn = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: false),
                    GUID = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttendanceAgent", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceAgent_TenantId_AgentKey",
                schema: "Attendance",
                table: "AttendanceAgent",
                columns: new[] { "TenantId", "AgentKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceAgent_TenantId_Name",
                schema: "Attendance",
                table: "AttendanceAgent",
                columns: new[] { "TenantId", "Name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AttendanceAgent",
                schema: "Attendance");

            migrationBuilder.DropColumn(
                name: "ConnectionState",
                schema: "Attendance",
                table: "AttendanceDevice");

            migrationBuilder.DropColumn(
                name: "Host",
                schema: "Attendance",
                table: "AttendanceDevice");

            migrationBuilder.DropColumn(
                name: "LastError",
                schema: "Attendance",
                table: "AttendanceDevice");

            migrationBuilder.DropColumn(
                name: "LastExtractionAt",
                schema: "Attendance",
                table: "AttendanceDevice");

            migrationBuilder.DropColumn(
                name: "LastExtractionCount",
                schema: "Attendance",
                table: "AttendanceDevice");

            migrationBuilder.DropColumn(
                name: "Port",
                schema: "Attendance",
                table: "AttendanceDevice");

            migrationBuilder.DropColumn(
                name: "TotalExtractedCount",
                schema: "Attendance",
                table: "AttendanceDevice");
        }
    }
}
