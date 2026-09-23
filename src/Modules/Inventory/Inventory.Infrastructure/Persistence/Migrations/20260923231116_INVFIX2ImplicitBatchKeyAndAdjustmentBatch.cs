using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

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
