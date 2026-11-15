using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class JUniqueOrder : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ItemGroups_ParentId",
            schema: "inv",
            table: "ItemGroups");

        migrationBuilder.AddColumn<int>(
            name: "SortOrder",
            schema: "inv",
            table: "UnitsOfMeasure",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "SortOrder",
            schema: "inv",
            table: "ItemGroups",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "SortOrder",
            schema: "inv",
            table: "ItemAttributes",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateIndex(
            name: "IX_UnitsOfMeasure_SortOrder",
            schema: "inv",
            table: "UnitsOfMeasure",
            column: "SortOrder");

        migrationBuilder.CreateIndex(
            name: "IX_ItemGroups_ParentId_SortOrder",
            schema: "inv",
            table: "ItemGroups",
            columns: new[] { "ParentId", "SortOrder" });

        migrationBuilder.CreateIndex(
            name: "IX_ItemAttributeValues_AttributeId_SortOrder",
            schema: "inv",
            table: "ItemAttributeValues",
            columns: new[] { "AttributeId", "SortOrder" });

        migrationBuilder.CreateIndex(
            name: "IX_ItemAttributes_SortOrder",
            schema: "inv",
            table: "ItemAttributes",
            column: "SortOrder");

        // J (D-7, R6): the display order is unique within its scope. Existing rows are numbered 1..n in their current order
        // (order, then name) - a scope with a duplicate or an order below 1 is renumbered whole; a clean scope is kept. The
        // constraints are UNIQUE NULLS NOT DISTINCT ... DEFERRABLE INITIALLY DEFERRED (Postgres 15+; 17 in the container), so a
        // reorder may swap two rows inside one transaction. EF can't model a deferrable constraint: the model holds the plain
        // indexes above. One-way for data (R12).
        migrationBuilder.Sql("""
        WITH n AS (SELECT "Id", row_number() OVER (ORDER BY "NameAr", "Id") AS rn FROM inv."UnitsOfMeasure")
        UPDATE inv."UnitsOfMeasure" u SET "SortOrder" = n.rn FROM n WHERE u."Id" = n."Id";
        WITH n AS (SELECT "Id", row_number() OVER (ORDER BY "NameAr", "Id") AS rn FROM inv."ItemAttributes")
        UPDATE inv."ItemAttributes" a SET "SortOrder" = n.rn FROM n WHERE a."Id" = n."Id";
        WITH n AS (SELECT "Id", row_number() OVER (PARTITION BY "ParentId" ORDER BY "NameAr", "Id") AS rn FROM inv."ItemGroups")
        UPDATE inv."ItemGroups" g SET "SortOrder" = n.rn FROM n WHERE g."Id" = n."Id";

        WITH bad AS (
            SELECT "AttributeId" FROM inv."ItemAttributeValues"
            GROUP BY "AttributeId" HAVING count(*) <> count(DISTINCT "SortOrder") OR min("SortOrder") < 1),
        n AS (
            SELECT v."Id", row_number() OVER (PARTITION BY v."AttributeId" ORDER BY v."SortOrder", v."Value", v."Id") AS rn
            FROM inv."ItemAttributeValues" v JOIN bad b ON b."AttributeId" = v."AttributeId")
        UPDATE inv."ItemAttributeValues" v SET "SortOrder" = n.rn FROM n WHERE v."Id" = n."Id";

        ALTER TABLE inv."UnitsOfMeasure" ADD CONSTRAINT "UX_SortOrder_UnitsOfMeasure"
            UNIQUE ("SortOrder") DEFERRABLE INITIALLY DEFERRED;
        ALTER TABLE inv."ItemAttributes" ADD CONSTRAINT "UX_SortOrder_ItemAttributes"
            UNIQUE ("SortOrder") DEFERRABLE INITIALLY DEFERRED;
        ALTER TABLE inv."ItemGroups" ADD CONSTRAINT "UX_SortOrder_ItemGroups"
            UNIQUE NULLS NOT DISTINCT ("ParentId", "SortOrder") DEFERRABLE INITIALLY DEFERRED;
        ALTER TABLE inv."ItemAttributeValues" ADD CONSTRAINT "UX_SortOrder_ItemAttributeValues"
            UNIQUE ("AttributeId", "SortOrder") DEFERRABLE INITIALLY DEFERRED;
        ALTER TABLE inv."UnitsOfMeasure" ADD CONSTRAINT "CK_UnitsOfMeasure_SortOrder" CHECK ("SortOrder" >= 1);
        ALTER TABLE inv."ItemAttributes" ADD CONSTRAINT "CK_ItemAttributes_SortOrder" CHECK ("SortOrder" >= 1);
        ALTER TABLE inv."ItemGroups" ADD CONSTRAINT "CK_ItemGroups_SortOrder" CHECK ("SortOrder" >= 1);
        ALTER TABLE inv."ItemAttributeValues" ADD CONSTRAINT "CK_ItemAttributeValues_SortOrder" CHECK ("SortOrder" >= 1);
        """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_UnitsOfMeasure_SortOrder",
            schema: "inv",
            table: "UnitsOfMeasure");

        migrationBuilder.DropIndex(
            name: "IX_ItemGroups_ParentId_SortOrder",
            schema: "inv",
            table: "ItemGroups");

        migrationBuilder.DropIndex(
            name: "IX_ItemAttributeValues_AttributeId_SortOrder",
            schema: "inv",
            table: "ItemAttributeValues");

        migrationBuilder.DropIndex(
            name: "IX_ItemAttributes_SortOrder",
            schema: "inv",
            table: "ItemAttributes");

        migrationBuilder.DropColumn(
            name: "SortOrder",
            schema: "inv",
            table: "UnitsOfMeasure");

        migrationBuilder.DropColumn(
            name: "SortOrder",
            schema: "inv",
            table: "ItemGroups");

        migrationBuilder.DropColumn(
            name: "SortOrder",
            schema: "inv",
            table: "ItemAttributes");

        migrationBuilder.CreateIndex(
            name: "IX_ItemGroups_ParentId",
            schema: "inv",
            table: "ItemGroups",
            column: "ParentId");
    }
}
