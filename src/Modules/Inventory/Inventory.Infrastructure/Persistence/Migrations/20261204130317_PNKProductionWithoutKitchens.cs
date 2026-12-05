using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class PNKProductionWithoutKitchens : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Warehouses_KitchenId",
            schema: "inv",
            table: "Warehouses");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Doc_Issue",
            schema: "inv",
            table: "StockDocuments");

        migrationBuilder.DropIndex(
            name: "IX_PurchaseOrders_KitchenId",
            schema: "inv",
            table: "PurchaseOrders");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "inv",
            table: "Warehouses");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "inv",
            table: "StockDocuments");

        migrationBuilder.DropColumn(
            name: "KitchenRequestId",
            schema: "inv",
            table: "StockDocuments");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "inv",
            table: "StockDocuments");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "inv",
            table: "PurchaseOrders");

        migrationBuilder.DropIndex(
            name: "IX_PurchaseOrders_SeasonId",
            schema: "inv",
            table: "PurchaseOrders");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "inv",
            table: "PurchaseOrders");

        migrationBuilder.AddColumn<Guid>(
            name: "FundId",
            schema: "inv",
            table: "PurchaseOrders",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrders_FundId",
            schema: "inv",
            table: "PurchaseOrders",
            column: "FundId");

        migrationBuilder.AddColumn<Guid>(
            name: "CategoryId",
            schema: "inv",
            table: "Warehouses",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<bool>(
            name: "IsKitchenStore",
            schema: "inv",
            table: "Warehouses",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "WarehouseCategories",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                OutsideMainStock = table.Column<bool>(type: "boolean", nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_WarehouseCategories", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_Warehouses_CategoryId",
            schema: "inv",
            table: "Warehouses",
            column: "CategoryId");

        migrationBuilder.CreateIndex(
            name: "UX_Warehouses_KitchenStore",
            schema: "inv",
            table: "Warehouses",
            column: "IsKitchenStore",
            unique: true,
            filter: "\"IsKitchenStore\"");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Doc_Issue",
            schema: "inv",
            table: "StockDocuments",
            sql: "\"DocType\" <> 3 OR \"IsReturn\" OR (\"IssueTo\" = 1 AND \"FamilyId\" IS NOT NULL) OR (\"IssueTo\" = 2 AND \"ExternalRefType\" IS NOT NULL) OR (\"IssueTo\" = 3 AND \"Reason\" IS NOT NULL) OR (\"IssueTo\" = 4 AND \"SupplierId\" IS NOT NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_WarehouseCategories_Code",
            schema: "inv",
            table: "WarehouseCategories",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_WarehouseCategories_SortOrder",
            schema: "inv",
            table: "WarehouseCategories",
            column: "SortOrder");

        // D12: the WC- code sequence, the unique display order, the seeded «عام» holding every existing warehouse
        // (old kitchen stores included); D7: the one hidden system kitchen store «مخزن المطبخ» (its fund is filled at
        // boot by WarehouseFundSeeder - the Kitchen fund).
        migrationBuilder.Sql("""
            CREATE SEQUENCE IF NOT EXISTS inv.wc_code_seq;
            ALTER TABLE inv."WarehouseCategories" ADD CONSTRAINT "UX_SortOrder_WarehouseCategories"
                UNIQUE ("SortOrder") DEFERRABLE INITIALLY DEFERRED;
            ALTER TABLE inv."WarehouseCategories" ADD CONSTRAINT "CK_WarehouseCategories_SortOrder" CHECK ("SortOrder" >= 1);
            INSERT INTO inv."WarehouseCategories" ("Id", "Code", "NameAr", "OutsideMainStock", "Notes", "SortOrder", "IsActive", "CreatedAtUtc")
            SELECT '0193a000-0000-7000-8000-00000000c001'::uuid, 'WC-' || lpad(nextval('inv.wc_code_seq')::text, 4, '0'),
                   'عام', false, NULL, 1, true, now()
            WHERE NOT EXISTS (SELECT 1 FROM inv."WarehouseCategories" WHERE "Code" = 'WC-0001');
            UPDATE inv."Warehouses" SET "CategoryId" = (SELECT "Id" FROM inv."WarehouseCategories" WHERE "Code" = 'WC-0001')
            WHERE "CategoryId" = '00000000-0000-0000-0000-000000000000';
            INSERT INTO inv."Warehouses" ("Id", "Code", "NameAr", "WarehouseType", "Address", "Notes", "IsActive", "CreatedAtUtc",
                   "RequireReceiving", "IsKitchenStore", "CategoryId")
            SELECT '0193a000-0000-7000-8000-00000000c002'::uuid, 'WH-' || lpad(nextval('inv.wh_code_seq')::text, 4, '0'),
                   'مخزن المطبخ', 4, NULL, 'مخزن النظام لفائض مشتريات بنود الإنتاج', true, now(), false, true,
                   (SELECT "Id" FROM inv."WarehouseCategories" WHERE "Code" = 'WC-0001')
            WHERE NOT EXISTS (SELECT 1 FROM inv."Warehouses" WHERE "IsKitchenStore");
            """);

        migrationBuilder.AddForeignKey(
            name: "FK_Warehouses_WarehouseCategories_CategoryId",
            schema: "inv",
            table: "Warehouses",
            column: "CategoryId",
            principalSchema: "inv",
            principalTable: "WarehouseCategories",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        // Production without kitchens: forward only - rollback is the pre-release dump (the Kitchen side drops data).
        throw new NotSupportedException("PNKProductionWithoutKitchens is forward-only; restore the pre-release pg_dump.");
}
