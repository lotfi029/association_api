using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261230121537_NotificationsMorning : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Days",
            schema: "ntf",
            table: "Notifications",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "Stage",
            schema: "ntf",
            table: "Notifications",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateOnly>(
            name: "Date",
            schema: "ntf",
            table: "Matters",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "Stage",
            schema: "ntf",
            table: "Matters",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateTable(
            name: "Mornings",
            schema: "ntf",
            columns: table => new
            {
                Kind = table.Column<int>(type: "integer", nullable: false),
                ToldOn = table.Column<DateOnly>(type: "date", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_Mornings", x => x.Kind));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Mornings",
            schema: "ntf");

        migrationBuilder.DropColumn(
            name: "Days",
            schema: "ntf",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "Stage",
            schema: "ntf",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "Date",
            schema: "ntf",
            table: "Matters");

        migrationBuilder.DropColumn(
            name: "Stage",
            schema: "ntf",
            table: "Matters");
    }
}
