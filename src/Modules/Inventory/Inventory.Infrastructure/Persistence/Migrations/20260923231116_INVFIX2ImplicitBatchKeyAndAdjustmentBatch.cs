using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <summary>
/// INV-FIX-7/low. <c>Down()</c> is scaffolded but is NOT safe to run against a database that has
/// taken any real writes since this migration's own <c>Up()</c> - re-widening
/// <c>StockAdjustmentItems.BatchId</c> back to non-nullable would need a real (non-<c>Guid.Empty</c>)
/// value backfilled onto every untracked-product line first (there is none to backfill from), and
/// restoring the old, narrower <c>IX_ProductBatches_ProductId_BatchNumber</c> unique index fails
/// outright the moment more than one implicit batch exists per product (exactly what D1's own
/// supplier/unit-value split creates on purpose). Documented here as one-way in practice, not
/// re-tested by rolling it back against real data - the scaffolded <c>Down()</c> is kept for the
/// EF model snapshot's own sake, matching FIX-2's own <c>xmin</c> migration precedent, not as a
/// claim that running it is safe.
/// </summary>
/// <inheritdoc />
public partial class INVFIX2ImplicitBatchKeyAndAdjustmentBatch : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ProductBatches_ProductId_BatchNumber",
            schema: "inv",
            table: "ProductBatches");

        migrationBuilder.AlterColumn<Guid>(
            name: "BatchId",
            schema: "inv",
            table: "StockAdjustmentItems",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.CreateIndex(
            name: "UX_ProductBatches_Implicit",
            schema: "inv",
            table: "ProductBatches",
            columns: new[] { "ProductId", "SupplierId", "UnitValue" },
            unique: true,
            filter: "\"IsActive\" AND \"BatchNumber\" = '(none)'")
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "UX_ProductBatches_Tracked",
            schema: "inv",
            table: "ProductBatches",
            columns: new[] { "ProductId", "BatchNumber" },
            unique: true,
            filter: "\"IsActive\" AND \"BatchNumber\" <> '(none)'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "UX_ProductBatches_Implicit",
            schema: "inv",
            table: "ProductBatches");

        migrationBuilder.DropIndex(
            name: "UX_ProductBatches_Tracked",
            schema: "inv",
            table: "ProductBatches");

        migrationBuilder.AlterColumn<Guid>(
            name: "BatchId",
            schema: "inv",
            table: "StockAdjustmentItems",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProductBatches_ProductId_BatchNumber",
            schema: "inv",
            table: "ProductBatches",
            columns: new[] { "ProductId", "BatchNumber" },
            unique: true,
            filter: "\"IsActive\"");
    }
}
