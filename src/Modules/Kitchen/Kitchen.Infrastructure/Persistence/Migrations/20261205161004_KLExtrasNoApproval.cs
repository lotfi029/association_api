using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KLExtrasNoApproval : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Plan A1 / Q2 (owner-directed BR-007 exception, pg_dump first): extras need no approval any more, so the pending (1)
        // and rejected (3) extras and their status history are deleted; approved (2) and cancelled (4) extras are kept.
        // A bare SELECT fails inside the idempotent script's DO block (production deploy 2026-12-05), hence PERFORM.
        // History rows are insert-only and leave only through kit.purge_rows. None of these extras ever reached a line.
        migrationBuilder.Sql("""
            DO $kl$
            BEGIN
                PERFORM kit.purge_rows('ProductionExtraStatusHistory',
                    COALESCE((SELECT array_agg(h."Id") FROM kit."ProductionExtraStatusHistory" h
                              JOIN kit."ProductionExtras" e ON e."Id" = h."ExtraId" WHERE e."Status" IN (1, 3)), '{}'::uuid[]));
                DELETE FROM kit."ProductionExtras" WHERE "Status" IN (1, 3);
            END $kl$;
            """);

        migrationBuilder.DropCheckConstraint(
            name: "CK_ProductionExtras_ReasonText",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ProductionExtras_Status",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropColumn(
            name: "ApprovalRequired",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropColumn(
            name: "DecidedAtUtc",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropColumn(
            name: "DecidedByEmployeeId",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropColumn(
            name: "DecisionNote",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.AlterColumn<string>(
            name: "ReasonText",
            schema: "kit",
            table: "ProductionExtras",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(500)",
            oldMaxLength: 500);

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProductionExtras_ReasonText",
            schema: "kit",
            table: "ProductionExtras",
            sql: "\"ReasonText\" IS NULL OR char_length(btrim(\"ReasonText\")) BETWEEN 3 AND 500");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProductionExtras_Status",
            schema: "kit",
            table: "ProductionExtras",
            sql: "\"Status\" IN (2, 4)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The deleted extras and decision data are not brought back: restore the pre-release dump for that.
        migrationBuilder.DropCheckConstraint(
            name: "CK_ProductionExtras_ReasonText",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ProductionExtras_Status",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.AlterColumn<string>(
            name: "ReasonText",
            schema: "kit",
            table: "ProductionExtras",
            type: "character varying(500)",
            maxLength: 500,
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "character varying(500)",
            oldMaxLength: 500,
            oldNullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "ApprovalRequired",
            schema: "kit",
            table: "ProductionExtras",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTime>(
            name: "DecidedAtUtc",
            schema: "kit",
            table: "ProductionExtras",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "DecidedByEmployeeId",
            schema: "kit",
            table: "ProductionExtras",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "DecisionNote",
            schema: "kit",
            table: "ProductionExtras",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProductionExtras_ReasonText",
            schema: "kit",
            table: "ProductionExtras",
            sql: "char_length(btrim(\"ReasonText\")) BETWEEN 3 AND 500");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProductionExtras_Status",
            schema: "kit",
            table: "ProductionExtras",
            sql: "\"Status\" BETWEEN 1 AND 4");
    }
}
