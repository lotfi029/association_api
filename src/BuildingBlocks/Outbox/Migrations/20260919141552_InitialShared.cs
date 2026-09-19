using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildingBlocks.Outbox.Migrations;

/// <inheritdoc />
public partial class InitialShared : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "shared");

        migrationBuilder.CreateTable(
            name: "audit_logs",
            schema: "shared",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                user_email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                ip_address = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                user_agent = table.Column<string>(type: "text", nullable: true),
                action = table.Column<int>(type: "integer", nullable: false),
                entity_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                entity_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                old_values = table.Column<string>(type: "jsonb", nullable: true),
                new_values = table.Column<string>(type: "jsonb", nullable: true),
                changed_columns = table.Column<string>(type: "jsonb", nullable: true),
                module = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                timestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                request_path = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                request_method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_audit_logs", x => x.id));

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            schema: "shared",
            columns: table => new
            {
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                handler_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                processed_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_inbox_messages", x => new { x.event_id, x.handler_name }));

        migrationBuilder.CreateTable(
            name: "outbox_messages",
            schema: "shared",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                type = table.Column<string>(type: "text", nullable: false),
                content = table.Column<string>(type: "jsonb", nullable: false),
                occurred_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                processed_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                attempts = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                error = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_outbox_messages", x => x.id));

        migrationBuilder.CreateIndex(
            name: "ix_audit_logs_entity",
            schema: "shared",
            table: "audit_logs",
            columns: new[] { "entity_name", "entity_id" });

        migrationBuilder.CreateIndex(
            name: "ix_audit_logs_timestamp",
            schema: "shared",
            table: "audit_logs",
            column: "timestamp",
            descending: new bool[0]);

        migrationBuilder.CreateIndex(
            name: "ix_audit_logs_user_timestamp",
            schema: "shared",
            table: "audit_logs",
            columns: new[] { "user_id", "timestamp" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: "shared",
            table: "outbox_messages",
            column: "occurred_utc",
            filter: "processed_utc IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "audit_logs",
            schema: "shared");

        migrationBuilder.DropTable(
            name: "inbox_messages",
            schema: "shared");

        migrationBuilder.DropTable(
            name: "outbox_messages",
            schema: "shared");
    }
}
