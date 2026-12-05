using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KLA6KitchenWarehouses : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "KitchenWarehouses",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                IsDefault = table.Column<bool>(type: "boolean", nullable: false),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_KitchenWarehouses", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_KitchenWarehouses_WarehouseId",
            schema: "kit",
            table: "KitchenWarehouses",
            column: "WarehouseId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_KitchenWarehouses_Default",
            schema: "kit",
            table: "KitchenWarehouses",
            column: "IsDefault",
            unique: true,
            filter: "\"IsDefault\"");

        // KL-A6: fill «مخازن المطبخ» from the production settings' default warehouse and the warehouses of open lines (never
        // the hidden kitchen store); one default - the settings' warehouse, else the first row.
        migrationBuilder.Sql("""
            INSERT INTO kit."KitchenWarehouses" ("Id", "WarehouseId", "IsDefault", "SortOrder", "IsActive", "CreatedAtUtc")
            SELECT gen_random_uuid(), x."WarehouseId", false, row_number() OVER (ORDER BY x.pri, x."WarehouseId"), true, now()
            FROM (
                SELECT w."WarehouseId", min(w.pri) AS pri
                FROM (
                    SELECT s."DefaultWarehouseId" AS "WarehouseId", 0 AS pri FROM kit."ProductionSettings" s WHERE s."DefaultWarehouseId" IS NOT NULL
                    UNION ALL
                    SELECT l."WarehouseId", 1 FROM kit."ProductionLines" l WHERE l."WarehouseId" IS NOT NULL AND l."Status" NOT IN (8, 9, 10)
                ) w
                JOIN inv."Warehouses" iw ON iw."Id" = w."WarehouseId" AND NOT iw."IsKitchenStore"
                GROUP BY w."WarehouseId"
            ) x;
            UPDATE kit."KitchenWarehouses" SET "IsDefault" = true
            WHERE "Id" = (SELECT "Id" FROM kit."KitchenWarehouses" ORDER BY "SortOrder" LIMIT 1);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable(
            name: "KitchenWarehouses",
            schema: "kit");
}
