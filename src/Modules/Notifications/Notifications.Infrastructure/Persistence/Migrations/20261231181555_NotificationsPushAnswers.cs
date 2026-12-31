using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261231181555_NotificationsPushAnswers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Trials had no end before: the one hour that they have now.
        migrationBuilder.Sql("""UPDATE ntf."Pushes" SET "UntilUtc" = "SavedAtUtc" + interval '1 hour' WHERE "UntilUtc" IS NULL;""");

        migrationBuilder.AlterColumn<DateTimeOffset>(
            name: "UntilUtc",
            schema: "ntf",
            table: "Pushes",
            type: "timestamp with time zone",
            nullable: false,
            oldClrType: typeof(DateTimeOffset),
            oldType: "timestamp with time zone",
            oldNullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "Endpoint",
            schema: "ntf",
            table: "Devices",
            type: "text",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "text");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""DELETE FROM ntf."Devices" WHERE "Endpoint" IS NULL;""");

        migrationBuilder.AlterColumn<DateTimeOffset>(
            name: "UntilUtc",
            schema: "ntf",
            table: "Pushes",
            type: "timestamp with time zone",
            nullable: true,
            oldClrType: typeof(DateTimeOffset),
            oldType: "timestamp with time zone");

        migrationBuilder.AlterColumn<string>(
            name: "Endpoint",
            schema: "ntf",
            table: "Devices",
            type: "text",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "text",
            oldNullable: true);
    }
}
