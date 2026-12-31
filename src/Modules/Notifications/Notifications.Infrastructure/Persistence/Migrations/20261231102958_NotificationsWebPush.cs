using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261231102958_NotificationsWebPush : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Devices",
            schema: "ntf",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<Guid>(type: "uuid", nullable: false),
                Endpoint = table.Column<string>(type: "text", nullable: false),
                P256dh = table.Column<string>(type: "text", nullable: false),
                Auth = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_Devices", x => x.Id));

        migrationBuilder.CreateTable(
            name: "DeviceEmployees",
            schema: "ntf",
            columns: table => new
            {
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                IsOn = table.Column<bool>(type: "boolean", nullable: false),
                IsPaused = table.Column<bool>(type: "boolean", nullable: false),
                LastSignInAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                IsOwner = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeviceEmployees", x => new { x.DeviceId, x.EmployeeId });
                table.ForeignKey(
                    name: "FK_DeviceEmployees_Devices_DeviceId",
                    column: x => x.DeviceId,
                    principalSchema: "ntf",
                    principalTable: "Devices",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Pushes",
            schema: "ntf",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                What = table.Column<int>(type: "integer", nullable: false),
                NotificationId = table.Column<Guid>(type: "uuid", nullable: true),
                SavedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                NextTryAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Tries = table.Column<int>(type: "integer", nullable: false),
                UntilUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                EndedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                End = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Pushes", x => x.Id);
                table.ForeignKey(
                    name: "FK_Pushes_Devices_DeviceId",
                    column: x => x.DeviceId,
                    principalSchema: "ntf",
                    principalTable: "Devices",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Pushes_Notifications_NotificationId",
                    column: x => x.NotificationId,
                    principalSchema: "ntf",
                    principalTable: "Notifications",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DeviceEmployees_EmployeeId",
            schema: "ntf",
            table: "DeviceEmployees",
            column: "EmployeeId");

        migrationBuilder.CreateIndex(
            name: "IX_Devices_Endpoint",
            schema: "ntf",
            table: "Devices",
            column: "Endpoint",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Devices_Number",
            schema: "ntf",
            table: "Devices",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Pushes_DeviceId",
            schema: "ntf",
            table: "Pushes",
            column: "DeviceId");

        migrationBuilder.CreateIndex(
            name: "IX_Pushes_NextTryAtUtc",
            schema: "ntf",
            table: "Pushes",
            column: "NextTryAtUtc",
            filter: "\"NextTryAtUtc\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Pushes_NotificationId",
            schema: "ntf",
            table: "Pushes",
            column: "NotificationId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DeviceEmployees",
            schema: "ntf");

        migrationBuilder.DropTable(
            name: "Pushes",
            schema: "ntf");

        migrationBuilder.DropTable(
            name: "Devices",
            schema: "ntf");
    }
}
