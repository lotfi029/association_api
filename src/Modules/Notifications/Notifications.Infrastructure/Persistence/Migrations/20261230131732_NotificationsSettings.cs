using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261230131732_NotificationsSettings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Days",
            schema: "ntf",
            columns: table => new
            {
                Kind = table.Column<int>(type: "integer", nullable: false),
                Days = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Days", x => x.Kind);
            });

        migrationBuilder.CreateTable(
            name: "KindsOff",
            schema: "ntf",
            columns: table => new
            {
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KindsOff", x => new { x.EmployeeId, x.Kind });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Days",
            schema: "ntf");

        migrationBuilder.DropTable(
            name: "KindsOff",
            schema: "ntf");
    }
}
