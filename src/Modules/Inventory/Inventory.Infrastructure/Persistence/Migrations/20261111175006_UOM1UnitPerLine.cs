using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class UOM1UnitPerLine : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // UOM: the unit moves onto the batch (a balance is per (product, unit)) and onto each entry/count line; the
        // product's unit stays as its optional DEFAULT unit. Backfill = the product's current unit; no quantity, no
        // Stock row and no ledger row is touched.
        migrationBuilder.DropIndex(name: "UX_ProductBatches_Implicit", schema: "inv", table: "ProductBatches");

        migrationBuilder.AddColumn<Guid>(name: "UnitOfMeasureId", schema: "inv", table: "ProductBatches", type: "uuid", nullable: true);
        migrationBuilder.AddColumn<Guid>(name: "UnitOfMeasureId", schema: "inv", table: "StockEntryItems", type: "uuid", nullable: true);
        migrationBuilder.AddColumn<Guid>(name: "UnitOfMeasureId", schema: "inv", table: "StockCountItems", type: "uuid", nullable: true);

        migrationBuilder.Sql("""
            UPDATE inv."ProductBatches" b SET "UnitOfMeasureId" = p."UnitOfMeasureId" FROM inv."Products" p WHERE p."Id" = b."ProductId";
            UPDATE inv."StockEntryItems" i SET "UnitOfMeasureId" = p."UnitOfMeasureId" FROM inv."Products" p WHERE p."Id" = i."ProductId";
            UPDATE inv."StockCountItems" i SET "UnitOfMeasureId" = p."UnitOfMeasureId" FROM inv."Products" p WHERE p."Id" = i."ProductId";
            DO $uom$
            DECLARE missing bigint;
            BEGIN
              SELECT (SELECT count(*) FROM inv."ProductBatches" WHERE "UnitOfMeasureId" IS NULL)
                   + (SELECT count(*) FROM inv."StockEntryItems" WHERE "UnitOfMeasureId" IS NULL)
                   + (SELECT count(*) FROM inv."StockCountItems" WHERE "UnitOfMeasureId" IS NULL) INTO missing;
              IF missing > 0 THEN
                RAISE EXCEPTION 'UOM1UnitPerLine: % batch/line rows have no unit after the backfill', missing;
              END IF;
            END $uom$;
            """);

        migrationBuilder.AlterColumn<Guid>(name: "UnitOfMeasureId", schema: "inv", table: "ProductBatches", type: "uuid", nullable: false,
            oldClrType: typeof(Guid), oldType: "uuid", oldNullable: true);
        migrationBuilder.AlterColumn<Guid>(name: "UnitOfMeasureId", schema: "inv", table: "StockEntryItems", type: "uuid", nullable: false,
            oldClrType: typeof(Guid), oldType: "uuid", oldNullable: true);
        migrationBuilder.AlterColumn<Guid>(name: "UnitOfMeasureId", schema: "inv", table: "StockCountItems", type: "uuid", nullable: false,
            oldClrType: typeof(Guid), oldType: "uuid", oldNullable: true);
        migrationBuilder.AlterColumn<Guid>(name: "UnitOfMeasureId", schema: "inv", table: "Products", type: "uuid", nullable: true,
            oldClrType: typeof(Guid), oldType: "uuid");

        migrationBuilder.CreateIndex(name: "IX_StockEntryItems_UnitOfMeasureId", schema: "inv", table: "StockEntryItems", column: "UnitOfMeasureId");
        migrationBuilder.CreateIndex(name: "IX_StockCountItems_UnitOfMeasureId", schema: "inv", table: "StockCountItems", column: "UnitOfMeasureId");
        migrationBuilder.CreateIndex(name: "IX_ProductBatches_UnitOfMeasureId", schema: "inv", table: "ProductBatches", column: "UnitOfMeasureId");
        migrationBuilder.CreateIndex(
            name: "UX_ProductBatches_Implicit",
            schema: "inv",
            table: "ProductBatches",
            columns: new[] { "ProductId", "SupplierId", "UnitValue", "UnitOfMeasureId" },
            unique: true,
            filter: "\"IsActive\" AND \"BatchNumber\" = '(none)'")
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.AddForeignKey(name: "FK_ProductBatches_UnitsOfMeasure_UnitOfMeasureId", schema: "inv", table: "ProductBatches",
            column: "UnitOfMeasureId", principalSchema: "inv", principalTable: "UnitsOfMeasure", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
        migrationBuilder.AddForeignKey(name: "FK_StockCountItems_UnitsOfMeasure_UnitOfMeasureId", schema: "inv", table: "StockCountItems",
            column: "UnitOfMeasureId", principalSchema: "inv", principalTable: "UnitsOfMeasure", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
        migrationBuilder.AddForeignKey(name: "FK_StockEntryItems_UnitsOfMeasure_UnitOfMeasureId", schema: "inv", table: "StockEntryItems",
            column: "UnitOfMeasureId", principalSchema: "inv", principalTable: "UnitsOfMeasure", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The old shape has one unit per product: refuse once a product has batches in two units or has stock-bearing
        // batches but no default unit (restore the pre-UOM dump instead). A product with no unit and no batch is
        // given its first line's unit, else refused.
        migrationBuilder.Sql("""
            DO $uom$
            DECLARE bad bigint;
            BEGIN
              SELECT count(*) INTO bad FROM (
                SELECT b."ProductId" FROM inv."ProductBatches" b JOIN inv."Products" p ON p."Id" = b."ProductId"
                GROUP BY b."ProductId", p."UnitOfMeasureId"
                HAVING count(DISTINCT b."UnitOfMeasureId") > 1 OR bool_or(b."UnitOfMeasureId" IS DISTINCT FROM p."UnitOfMeasureId")) x;
              IF bad > 0 THEN
                RAISE EXCEPTION 'UOM1UnitPerLine Down: % products hold batches in another unit than their default - restore the pre-UOM dump', bad;
              END IF;
              UPDATE inv."Products" p SET "UnitOfMeasureId" = (SELECT i."UnitOfMeasureId" FROM inv."StockEntryItems" i WHERE i."ProductId" = p."Id" LIMIT 1)
               WHERE p."UnitOfMeasureId" IS NULL;
              IF EXISTS (SELECT 1 FROM inv."Products" WHERE "UnitOfMeasureId" IS NULL) THEN
                RAISE EXCEPTION 'UOM1UnitPerLine Down: products with no unit exist - restore the pre-UOM dump';
              END IF;
            END $uom$;
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_ProductBatches_UnitsOfMeasure_UnitOfMeasureId",
            schema: "inv",
            table: "ProductBatches");

        migrationBuilder.DropForeignKey(
            name: "FK_StockCountItems_UnitsOfMeasure_UnitOfMeasureId",
            schema: "inv",
            table: "StockCountItems");

        migrationBuilder.DropForeignKey(
            name: "FK_StockEntryItems_UnitsOfMeasure_UnitOfMeasureId",
            schema: "inv",
            table: "StockEntryItems");

        migrationBuilder.DropIndex(
            name: "IX_StockEntryItems_UnitOfMeasureId",
            schema: "inv",
            table: "StockEntryItems");

        migrationBuilder.DropIndex(
            name: "IX_StockCountItems_UnitOfMeasureId",
            schema: "inv",
            table: "StockCountItems");

        migrationBuilder.DropIndex(
            name: "IX_ProductBatches_UnitOfMeasureId",
            schema: "inv",
            table: "ProductBatches");

        migrationBuilder.DropIndex(
            name: "UX_ProductBatches_Implicit",
            schema: "inv",
            table: "ProductBatches");

        migrationBuilder.DropColumn(
            name: "UnitOfMeasureId",
            schema: "inv",
            table: "StockEntryItems");

        migrationBuilder.DropColumn(
            name: "UnitOfMeasureId",
            schema: "inv",
            table: "StockCountItems");

        migrationBuilder.DropColumn(
            name: "UnitOfMeasureId",
            schema: "inv",
            table: "ProductBatches");

        migrationBuilder.AlterColumn<Guid>(
            name: "UnitOfMeasureId",
            schema: "inv",
            table: "Products",
            type: "uuid",
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.CreateIndex(
            name: "UX_ProductBatches_Implicit",
            schema: "inv",
            table: "ProductBatches",
            columns: new[] { "ProductId", "SupplierId", "UnitValue" },
            unique: true,
            filter: "\"IsActive\" AND \"BatchNumber\" = '(none)'")
            .Annotation("Npgsql:NullsDistinct", false);
    }
}
