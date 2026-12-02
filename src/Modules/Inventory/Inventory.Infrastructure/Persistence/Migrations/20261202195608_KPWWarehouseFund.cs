using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KPWWarehouseFund : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "FundId",
            schema: "inv",
            table: "Warehouses",
            type: "uuid",
            nullable: true);

        // KPW: existing warehouses get a fund once - kitchen stores the system Kitchen fund (Kind 2), the others the
        // system General fund (Kind 1). Guarded: on a fresh database fin."Funds" doesn't exist yet and the boot fill
        // (WarehouseFundSeeder) does it instead.
        migrationBuilder.Sql("""
            DO $kpw$
            BEGIN
                IF to_regclass('fin."Funds"') IS NOT NULL THEN
                    UPDATE inv."Warehouses" w SET "FundId" = (
                        SELECT f."Id" FROM fin."Funds" f WHERE f."IsSystem" AND f."Kind" = 2 ORDER BY f."CreatedAtUtc" LIMIT 1)
                    WHERE w."FundId" IS NULL AND w."KitchenId" IS NOT NULL;
                    UPDATE inv."Warehouses" w SET "FundId" = (
                        SELECT f."Id" FROM fin."Funds" f WHERE f."IsSystem" AND f."Kind" = 1 ORDER BY f."CreatedAtUtc" LIMIT 1)
                    WHERE w."FundId" IS NULL;
                END IF;
            END $kpw$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn(
            name: "FundId",
            schema: "inv",
            table: "Warehouses");
}
