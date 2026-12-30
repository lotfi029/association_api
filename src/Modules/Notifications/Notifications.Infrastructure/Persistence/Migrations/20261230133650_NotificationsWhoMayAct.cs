using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261230133650_NotificationsWhoMayAct : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Text",
            schema: "ntf",
            table: "Notifications",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<bool>(
            name: "AllFunds",
            schema: "ntf",
            table: "Matters",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string[]>(
            name: "AllOf",
            schema: "ntf",
            table: "Matters",
            type: "text[]",
            nullable: false,
            defaultValue: new string[0]);

        migrationBuilder.AddColumn<Guid>(
            name: "DepartmentId",
            schema: "ntf",
            table: "Matters",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "FundId",
            schema: "ntf",
            table: "Matters",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "OnlyEmployeeId",
            schema: "ntf",
            table: "Matters",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "OpensId",
            schema: "ntf",
            table: "Matters",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "KindStarts",
            schema: "ntf",
            columns: table => new
            {
                Kind = table.Column<int>(type: "integer", nullable: false),
                AtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_KindStarts", x => x.Kind));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "KindStarts",
            schema: "ntf");

        migrationBuilder.DropColumn(
            name: "Text",
            schema: "ntf",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "AllFunds",
            schema: "ntf",
            table: "Matters");

        migrationBuilder.DropColumn(
            name: "AllOf",
            schema: "ntf",
            table: "Matters");

        migrationBuilder.DropColumn(
            name: "DepartmentId",
            schema: "ntf",
            table: "Matters");

        migrationBuilder.DropColumn(
            name: "FundId",
            schema: "ntf",
            table: "Matters");

        migrationBuilder.DropColumn(
            name: "OnlyEmployeeId",
            schema: "ntf",
            table: "Matters");

        migrationBuilder.DropColumn(
            name: "OpensId",
            schema: "ntf",
            table: "Matters");
    }
}
