using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace robeem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAgentSyncNow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextExtractionAt",
                schema: "Attendance",
                table: "AttendanceAgent",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Platform",
                schema: "Attendance",
                table: "AttendanceAgent",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "SyncCompletedAt",
                schema: "Attendance",
                table: "AttendanceAgent",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SyncCompletedId",
                schema: "Attendance",
                table: "AttendanceAgent",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SyncRequestId",
                schema: "Attendance",
                table: "AttendanceAgent",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "SyncRequestedAt",
                schema: "Attendance",
                table: "AttendanceAgent",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SyncRequestedBy",
                schema: "Attendance",
                table: "AttendanceAgent",
                type: "character varying(255)",
                maxLength: 255,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SyncSummary",
                schema: "Attendance",
                table: "AttendanceAgent",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NextExtractionAt",
                schema: "Attendance",
                table: "AttendanceAgent");

            migrationBuilder.DropColumn(
                name: "Platform",
                schema: "Attendance",
                table: "AttendanceAgent");

            migrationBuilder.DropColumn(
                name: "SyncCompletedAt",
                schema: "Attendance",
                table: "AttendanceAgent");

            migrationBuilder.DropColumn(
                name: "SyncCompletedId",
                schema: "Attendance",
                table: "AttendanceAgent");

            migrationBuilder.DropColumn(
                name: "SyncRequestId",
                schema: "Attendance",
                table: "AttendanceAgent");

            migrationBuilder.DropColumn(
                name: "SyncRequestedAt",
                schema: "Attendance",
                table: "AttendanceAgent");

            migrationBuilder.DropColumn(
                name: "SyncRequestedBy",
                schema: "Attendance",
                table: "AttendanceAgent");

            migrationBuilder.DropColumn(
                name: "SyncSummary",
                schema: "Attendance",
                table: "AttendanceAgent");
        }
    }
}
