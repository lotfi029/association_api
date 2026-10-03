using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildingBlocks.Outbox.Migrations;

/// <inheritdoc />
public partial class RV2OutboxNextAttempt : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.AddColumn<DateTimeOffset>(
            name: "next_attempt_utc",
            schema: "shared",
            table: "outbox_messages",
            type: "timestamp with time zone",
            nullable: true);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn(
            name: "next_attempt_utc",
            schema: "shared",
            table: "outbox_messages");
}
