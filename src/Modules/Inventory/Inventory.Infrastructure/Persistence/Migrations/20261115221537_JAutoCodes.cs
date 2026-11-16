using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class JAutoCodes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Code",
            schema: "inv",
            table: "UnitsOfMeasure",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Code",
            schema: "inv",
            table: "ItemGroups",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Code",
            schema: "inv",
            table: "ItemAttributes",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "");

        // J (D-6, R3): one sequence per setup lookup. Existing rows keep every code they have; rows with no code (the
        // three new columns, and any blank warehouse code) get one in creation order; each sequence starts past the
        // highest numeric suffix already used, so a generated code never meets a typed one. One-way (R12).
        migrationBuilder.Sql("""
            CREATE SEQUENCE IF NOT EXISTS inv.wh_code_seq;
            CREATE SEQUENCE IF NOT EXISTS inv.uom_code_seq;
            CREATE SEQUENCE IF NOT EXISTS inv.grp_code_seq;
            CREATE SEQUENCE IF NOT EXISTS inv.att_code_seq;

            -- A DO block, not a bare SELECT: the idempotent script runs this inside PL/pgSQL (FamiliesV1's lesson).
            DO $seq$ BEGIN PERFORM setval('inv.wh_code_seq', GREATEST(1, COALESCE((
                SELECT max(substring("Code" from '^WH-([0-9]{1,9})$')::bigint) FROM inv."Warehouses"
                WHERE "Code" ~ '^WH-[0-9]{1,9}$'), 0)), COALESCE((
                SELECT max(substring("Code" from '^WH-([0-9]{1,9})$')::bigint) FROM inv."Warehouses"
                WHERE "Code" ~ '^WH-[0-9]{1,9}$'), 0) > 0); END $seq$;

            UPDATE inv."Warehouses" w SET "Code" = 'WH-' || lpad(nextval('inv.wh_code_seq')::text, 4, '0')
            FROM (SELECT "Id" FROM inv."Warehouses" WHERE btrim("Code") = '' ORDER BY "CreatedAtUtc", "Id") b
            WHERE w."Id" = b."Id";

            WITH n AS (SELECT "Id", row_number() OVER (ORDER BY "CreatedAtUtc", "Id") AS rn FROM inv."UnitsOfMeasure")
            UPDATE inv."UnitsOfMeasure" u SET "Code" = 'UOM-' || lpad(n.rn::text, 4, '0') FROM n WHERE u."Id" = n."Id";
            WITH n AS (SELECT "Id", row_number() OVER (ORDER BY "CreatedAtUtc", "Id") AS rn FROM inv."ItemGroups")
            UPDATE inv."ItemGroups" g SET "Code" = 'GRP-' || lpad(n.rn::text, 4, '0') FROM n WHERE g."Id" = n."Id";
            WITH n AS (SELECT "Id", row_number() OVER (ORDER BY "CreatedAtUtc", "Id") AS rn FROM inv."ItemAttributes")
            UPDATE inv."ItemAttributes" a SET "Code" = 'ATT-' || lpad(n.rn::text, 4, '0') FROM n WHERE a."Id" = n."Id";

            DO $seq$ BEGIN PERFORM setval('inv.uom_code_seq', GREATEST(1, (SELECT count(*) FROM inv."UnitsOfMeasure")), (SELECT count(*) FROM inv."UnitsOfMeasure") > 0); END $seq$;
            DO $seq$ BEGIN PERFORM setval('inv.grp_code_seq', GREATEST(1, (SELECT count(*) FROM inv."ItemGroups")), (SELECT count(*) FROM inv."ItemGroups") > 0); END $seq$;
            DO $seq$ BEGIN PERFORM setval('inv.att_code_seq', GREATEST(1, (SELECT count(*) FROM inv."ItemAttributes")), (SELECT count(*) FROM inv."ItemAttributes") > 0); END $seq$;
            """);

        migrationBuilder.CreateIndex(
            name: "IX_UnitsOfMeasure_Code",
            schema: "inv",
            table: "UnitsOfMeasure",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ItemGroups_Code",
            schema: "inv",
            table: "ItemGroups",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ItemAttributes_Code",
            schema: "inv",
            table: "ItemAttributes",
            column: "Code",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // R12: one-way for data - a generated warehouse code stays; only the new columns, indexes and sequences go.
        migrationBuilder.Sql("""
            DROP SEQUENCE IF EXISTS inv.wh_code_seq;
            DROP SEQUENCE IF EXISTS inv.uom_code_seq;
            DROP SEQUENCE IF EXISTS inv.grp_code_seq;
            DROP SEQUENCE IF EXISTS inv.att_code_seq;
            """);

        migrationBuilder.DropIndex(
            name: "IX_UnitsOfMeasure_Code",
            schema: "inv",
            table: "UnitsOfMeasure");

        migrationBuilder.DropIndex(
            name: "IX_ItemGroups_Code",
            schema: "inv",
            table: "ItemGroups");

        migrationBuilder.DropIndex(
            name: "IX_ItemAttributes_Code",
            schema: "inv",
            table: "ItemAttributes");

        migrationBuilder.DropColumn(
            name: "Code",
            schema: "inv",
            table: "UnitsOfMeasure");

        migrationBuilder.DropColumn(
            name: "Code",
            schema: "inv",
            table: "ItemGroups");

        migrationBuilder.DropColumn(
            name: "Code",
            schema: "inv",
            table: "ItemAttributes");
    }
}
