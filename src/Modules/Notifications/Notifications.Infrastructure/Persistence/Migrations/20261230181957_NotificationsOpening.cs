using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class NotificationsOpening : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>(
            name: "CatchUpAfter",
            schema: "ntf",
            table: "CheckState",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<int[]>(
            name: "CatchUpKinds",
            schema: "ntf",
            table: "CheckState",
            type: "integer[]",
            nullable: false,
            defaultValue: new int[0]);

        migrationBuilder.AddColumn<bool>(
            name: "OpenForAll",
            schema: "ntf",
            table: "CheckState",
            type: "boolean",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "CatchUpAfter",
            schema: "ntf",
            table: "CheckState");

        migrationBuilder.DropColumn(
            name: "CatchUpKinds",
            schema: "ntf",
            table: "CheckState");

        migrationBuilder.DropColumn(
            name: "OpenForAll",
            schema: "ntf",
            table: "CheckState");
    }
}
