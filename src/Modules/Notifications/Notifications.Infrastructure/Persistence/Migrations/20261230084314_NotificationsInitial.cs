using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261230084314_NotificationsInitial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "ntf");

        migrationBuilder.CreateTable(
            name: "CheckState",
            schema: "ntf",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                LastRunAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_CheckState", x => x.Id));

        migrationBuilder.CreateTable(
            name: "Matters",
            schema: "ntf",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<int>(type: "integer", nullable: false),
                RecordId = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "text", nullable: false, collation: "ar_eg_icu"),
                AnyOf = table.Column<string[]>(type: "text[]", nullable: false),
                OpenedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                SolvedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_Matters", x => x.Id));

        migrationBuilder.CreateTable(
            name: "Notifications",
            schema: "ntf",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<int>(type: "integer", nullable: false),
                SentAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ReadAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_Notifications", x => x.Id));

        migrationBuilder.CreateTable(
            name: "NotificationMatters",
            schema: "ntf",
            columns: table => new
            {
                NotificationId = table.Column<Guid>(type: "uuid", nullable: false),
                MatterId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NotificationMatters", x => new { x.NotificationId, x.MatterId });
                table.ForeignKey(
                    name: "FK_NotificationMatters_Matters_MatterId",
                    column: x => x.MatterId,
                    principalSchema: "ntf",
                    principalTable: "Matters",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_NotificationMatters_Notifications_NotificationId",
                    column: x => x.NotificationId,
                    principalSchema: "ntf",
                    principalTable: "Notifications",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Matters_Kind_RecordId",
            schema: "ntf",
            table: "Matters",
            columns: new[] { "Kind", "RecordId" },
            unique: true,
            filter: "\"SolvedAtUtc\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_NotificationMatters_MatterId",
            schema: "ntf",
            table: "NotificationMatters",
            column: "MatterId");

        migrationBuilder.CreateIndex(
            name: "IX_Notifications_EmployeeId_SentAtUtc",
            schema: "ntf",
            table: "Notifications",
            columns: new[] { "EmployeeId", "SentAtUtc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "CheckState",
            schema: "ntf");

        migrationBuilder.DropTable(
            name: "NotificationMatters",
            schema: "ntf");

        migrationBuilder.DropTable(
            name: "Matters",
            schema: "ntf");

        migrationBuilder.DropTable(
            name: "Notifications",
            schema: "ntf");
    }
}
