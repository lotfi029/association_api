using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class INV3_P2_Masters : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // INV3 P7 (fresh-install fix): on an empty database the Inventory chain runs before Suppliers' InitialSup and
        // Beneficiaries' InitialBen, so SupplierProducts and BeneficiaryNeeds still sit in inv here with their FK to
        // inv.Products (InitialSup / InitialBen drop it after moving them). Drop it now, IF EXISTS, so Products can go; on a
        // database where they already moved (dev, production) these are no-ops. InitialSup / InitialBen drop it IF EXISTS.
        migrationBuilder.Sql("ALTER TABLE IF EXISTS inv.\"SupplierProducts\" DROP CONSTRAINT IF EXISTS \"FK_SupplierProducts_Products_ProductId\";");
        migrationBuilder.Sql("ALTER TABLE IF EXISTS inv.\"BeneficiaryNeeds\" DROP CONSTRAINT IF EXISTS \"FK_BeneficiaryNeeds_Products_ProductId\";");

        migrationBuilder.DropForeignKey(
            name: "FK_LendableUnits_Products_ProductId",
            schema: "inv",
            table: "LendableUnits");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductBatches_Products_ProductId",
            schema: "inv",
            table: "ProductBatches");

        migrationBuilder.DropForeignKey(
            name: "FK_PurchaseOrderLines_Products_ProductId",
            schema: "inv",
            table: "PurchaseOrderLines");

        migrationBuilder.DropForeignKey(
            name: "FK_RetirementRequestItems_Products_ProductId",
            schema: "inv",
            table: "RetirementRequestItems");

        migrationBuilder.DropForeignKey(
            name: "FK_Stock_Products_ProductId",
            schema: "inv",
            table: "Stock");

        migrationBuilder.DropForeignKey(
            name: "FK_StockCountItems_Products_ProductId",
            schema: "inv",
            table: "StockCountItems");

        migrationBuilder.DropForeignKey(
            name: "FK_StockEntryItems_Products_ProductId",
            schema: "inv",
            table: "StockEntryItems");

        migrationBuilder.DropForeignKey(
            name: "FK_StockTransactions_Products_ProductId",
            schema: "inv",
            table: "StockTransactions");

        migrationBuilder.DropTable(
            name: "ProductStockLevels",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "Products",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "ProductCategories",
            schema: "inv");

        migrationBuilder.CreateTable(
            name: "ItemAttributes",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_ItemAttributes", x => x.Id));

        migrationBuilder.CreateTable(
            name: "ItemGroups",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ItemGroups", x => x.Id);
                table.ForeignKey(
                    name: "FK_ItemGroups_ItemGroups_ParentId",
                    column: x => x.ParentId,
                    principalSchema: "inv",
                    principalTable: "ItemGroups",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "UomConversions",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FromUomId = table.Column<Guid>(type: "uuid", nullable: false),
                ToUomId = table.Column<Guid>(type: "uuid", nullable: false),
                Factor = table.Column<decimal>(type: "numeric(28,10)", precision: 28, scale: 10, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UomConversions", x => x.Id);
                table.CheckConstraint("CK_UomConversions_Factor", "\"Factor\" > 0");
                table.CheckConstraint("CK_UomConversions_Units", "\"FromUomId\" <> \"ToUomId\"");
                table.ForeignKey(
                    name: "FK_UomConversions_UnitsOfMeasure_FromUomId",
                    column: x => x.FromUomId,
                    principalSchema: "inv",
                    principalTable: "UnitsOfMeasure",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_UomConversions_UnitsOfMeasure_ToUomId",
                    column: x => x.ToUomId,
                    principalSchema: "inv",
                    principalTable: "UnitsOfMeasure",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ItemAttributeValues",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AttributeId = table.Column<Guid>(type: "uuid", nullable: false),
                Value = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ItemAttributeValues", x => x.Id);
                table.ForeignKey(
                    name: "FK_ItemAttributeValues_ItemAttributes_AttributeId",
                    column: x => x.AttributeId,
                    principalSchema: "inv",
                    principalTable: "ItemAttributes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Items",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                NameAr = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false, collation: "ar_eg_icu"),
                ItemGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                StockUomId = table.Column<Guid>(type: "uuid", nullable: false),
                IsTemplate = table.Column<bool>(type: "boolean", nullable: false),
                VariantOfId = table.Column<Guid>(type: "uuid", nullable: true),
                VariantKey = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                IsLendable = table.Column<bool>(type: "boolean", nullable: false),
                DefaultLoanDays = table.Column<int>(type: "integer", nullable: true),
                Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Items", x => x.Id);
                table.CheckConstraint("CK_Items_DefaultLoanDays", "\"DefaultLoanDays\" IS NULL OR \"DefaultLoanDays\" BETWEEN 1 AND 3650");
                table.CheckConstraint("CK_Items_Kind", "NOT (\"IsTemplate\" AND \"VariantOfId\" IS NOT NULL)");
                table.CheckConstraint("CK_Items_VariantKey", "(\"VariantOfId\" IS NULL) = (\"VariantKey\" IS NULL)");
                table.ForeignKey(
                    name: "FK_Items_ItemGroups_ItemGroupId",
                    column: x => x.ItemGroupId,
                    principalSchema: "inv",
                    principalTable: "ItemGroups",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Items_Items_VariantOfId",
                    column: x => x.VariantOfId,
                    principalSchema: "inv",
                    principalTable: "Items",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Items_UnitsOfMeasure_StockUomId",
                    column: x => x.StockUomId,
                    principalSchema: "inv",
                    principalTable: "UnitsOfMeasure",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ItemReorderLevels",
            schema: "inv",
            columns: table => new
            {
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                MinQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                LowStockNotifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ItemReorderLevels", x => new { x.ItemId, x.WarehouseId });
                table.CheckConstraint("CK_ItemReorderLevels_MinQty", "\"MinQty\" >= 0");
                table.ForeignKey(
                    name: "FK_ItemReorderLevels_Items_ItemId",
                    column: x => x.ItemId,
                    principalSchema: "inv",
                    principalTable: "Items",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ItemReorderLevels_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ItemTemplateAttributes",
            schema: "inv",
            columns: table => new
            {
                TemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                AttributeId = table.Column<Guid>(type: "uuid", nullable: false),
                SortOrder = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ItemTemplateAttributes", x => new { x.TemplateId, x.AttributeId });
                table.ForeignKey(
                    name: "FK_ItemTemplateAttributes_ItemAttributes_AttributeId",
                    column: x => x.AttributeId,
                    principalSchema: "inv",
                    principalTable: "ItemAttributes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ItemTemplateAttributes_Items_TemplateId",
                    column: x => x.TemplateId,
                    principalSchema: "inv",
                    principalTable: "Items",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ItemUoms",
            schema: "inv",
            columns: table => new
            {
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                UomId = table.Column<Guid>(type: "uuid", nullable: false),
                Factor = table.Column<decimal>(type: "numeric(28,10)", precision: 28, scale: 10, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ItemUoms", x => new { x.ItemId, x.UomId });
                table.CheckConstraint("CK_ItemUoms_Factor", "\"Factor\" > 0");
                table.ForeignKey(
                    name: "FK_ItemUoms_Items_ItemId",
                    column: x => x.ItemId,
                    principalSchema: "inv",
                    principalTable: "Items",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ItemUoms_UnitsOfMeasure_UomId",
                    column: x => x.UomId,
                    principalSchema: "inv",
                    principalTable: "UnitsOfMeasure",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ItemVariantAttributes",
            schema: "inv",
            columns: table => new
            {
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                AttributeId = table.Column<Guid>(type: "uuid", nullable: false),
                ValueId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ItemVariantAttributes", x => new { x.ItemId, x.AttributeId });
                table.ForeignKey(
                    name: "FK_ItemVariantAttributes_ItemAttributeValues_ValueId",
                    column: x => x.ValueId,
                    principalSchema: "inv",
                    principalTable: "ItemAttributeValues",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ItemVariantAttributes_ItemAttributes_AttributeId",
                    column: x => x.AttributeId,
                    principalSchema: "inv",
                    principalTable: "ItemAttributes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ItemVariantAttributes_Items_ItemId",
                    column: x => x.ItemId,
                    principalSchema: "inv",
                    principalTable: "Items",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ItemAttributes_NameAr",
            schema: "inv",
            table: "ItemAttributes",
            column: "NameAr",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ItemAttributeValues_AttributeId_Code",
            schema: "inv",
            table: "ItemAttributeValues",
            columns: new[] { "AttributeId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ItemAttributeValues_AttributeId_Value",
            schema: "inv",
            table: "ItemAttributeValues",
            columns: new[] { "AttributeId", "Value" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ItemGroups_ParentId",
            schema: "inv",
            table: "ItemGroups",
            column: "ParentId");

        migrationBuilder.CreateIndex(
            name: "IX_ItemReorderLevels_WarehouseId",
            schema: "inv",
            table: "ItemReorderLevels",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_Items_Code",
            schema: "inv",
            table: "Items",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Items_ItemGroupId",
            schema: "inv",
            table: "Items",
            column: "ItemGroupId");

        migrationBuilder.CreateIndex(
            name: "IX_Items_StockUomId",
            schema: "inv",
            table: "Items",
            column: "StockUomId");

        migrationBuilder.CreateIndex(
            name: "UX_Items_VariantKey",
            schema: "inv",
            table: "Items",
            columns: new[] { "VariantOfId", "VariantKey" },
            unique: true,
            filter: "\"VariantOfId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ItemTemplateAttributes_AttributeId",
            schema: "inv",
            table: "ItemTemplateAttributes",
            column: "AttributeId");

        migrationBuilder.CreateIndex(
            name: "IX_ItemUoms_UomId",
            schema: "inv",
            table: "ItemUoms",
            column: "UomId");

        migrationBuilder.CreateIndex(
            name: "IX_ItemVariantAttributes_AttributeId",
            schema: "inv",
            table: "ItemVariantAttributes",
            column: "AttributeId");

        migrationBuilder.CreateIndex(
            name: "IX_ItemVariantAttributes_ValueId",
            schema: "inv",
            table: "ItemVariantAttributes",
            column: "ValueId");

        migrationBuilder.CreateIndex(
            name: "IX_UomConversions_FromUomId",
            schema: "inv",
            table: "UomConversions",
            column: "FromUomId");

        migrationBuilder.CreateIndex(
            name: "IX_UomConversions_ToUomId",
            schema: "inv",
            table: "UomConversions",
            column: "ToUomId");

        migrationBuilder.AddForeignKey(
            name: "FK_LendableUnits_Items_ProductId",
            schema: "inv",
            table: "LendableUnits",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Items",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_ProductBatches_Items_ProductId",
            schema: "inv",
            table: "ProductBatches",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Items",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_PurchaseOrderLines_Items_ProductId",
            schema: "inv",
            table: "PurchaseOrderLines",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Items",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_RetirementRequestItems_Items_ProductId",
            schema: "inv",
            table: "RetirementRequestItems",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Items",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_Stock_Items_ProductId",
            schema: "inv",
            table: "Stock",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Items",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_StockCountItems_Items_ProductId",
            schema: "inv",
            table: "StockCountItems",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Items",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_StockEntryItems_Items_ProductId",
            schema: "inv",
            table: "StockEntryItems",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Items",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_StockTransactions_Items_ProductId",
            schema: "inv",
            table: "StockTransactions",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Items",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
        // INV3 (ERD §3): one conversion per unit pair in either direction - kg→g and g→kg are the same row.
        migrationBuilder.Sql("""CREATE UNIQUE INDEX "UX_UomConversions_Pair" ON inv."UomConversions" (LEAST("FromUomId", "ToUomId"), GREATEST("FromUomId", "ToUomId")) WHERE "IsActive";""");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""DROP INDEX IF EXISTS inv."UX_UomConversions_Pair";""");

        migrationBuilder.DropForeignKey(
            name: "FK_LendableUnits_Items_ProductId",
            schema: "inv",
            table: "LendableUnits");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductBatches_Items_ProductId",
            schema: "inv",
            table: "ProductBatches");

        migrationBuilder.DropForeignKey(
            name: "FK_PurchaseOrderLines_Items_ProductId",
            schema: "inv",
            table: "PurchaseOrderLines");

        migrationBuilder.DropForeignKey(
            name: "FK_RetirementRequestItems_Items_ProductId",
            schema: "inv",
            table: "RetirementRequestItems");

        migrationBuilder.DropForeignKey(
            name: "FK_Stock_Items_ProductId",
            schema: "inv",
            table: "Stock");

        migrationBuilder.DropForeignKey(
            name: "FK_StockCountItems_Items_ProductId",
            schema: "inv",
            table: "StockCountItems");

        migrationBuilder.DropForeignKey(
            name: "FK_StockEntryItems_Items_ProductId",
            schema: "inv",
            table: "StockEntryItems");

        migrationBuilder.DropForeignKey(
            name: "FK_StockTransactions_Items_ProductId",
            schema: "inv",
            table: "StockTransactions");

        migrationBuilder.DropTable(
            name: "ItemReorderLevels",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "ItemTemplateAttributes",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "ItemUoms",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "ItemVariantAttributes",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "UomConversions",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "ItemAttributeValues",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "Items",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "ItemAttributes",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "ItemGroups",
            schema: "inv");

        migrationBuilder.CreateTable(
            name: "ProductCategories",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                ParentCategoryId = table.Column<Guid>(type: "uuid", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductCategories", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProductCategories_ProductCategories_ParentCategoryId",
                    column: x => x.ParentCategoryId,
                    principalSchema: "inv",
                    principalTable: "ProductCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Products",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                DefaultLoanDays = table.Column<int>(type: "integer", nullable: true),
                Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                IsBatchTracked = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                IsLendable = table.Column<bool>(type: "boolean", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                ShelfLifeDays = table.Column<int>(type: "integer", nullable: true),
                Sku = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                UnitOfMeasureId = table.Column<Guid>(type: "uuid", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Products", x => x.Id);
                table.CheckConstraint("CK_Products_DefaultLoanDays", "\"DefaultLoanDays\" IS NULL OR \"DefaultLoanDays\" BETWEEN 1 AND 3650");
                table.ForeignKey(
                    name: "FK_Products_ProductCategories_CategoryId",
                    column: x => x.CategoryId,
                    principalSchema: "inv",
                    principalTable: "ProductCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Products_UnitsOfMeasure_UnitOfMeasureId",
                    column: x => x.UnitOfMeasureId,
                    principalSchema: "inv",
                    principalTable: "UnitsOfMeasure",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductStockLevels",
            schema: "inv",
            columns: table => new
            {
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                LowStockNotifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                MinimumQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductStockLevels", x => new { x.ProductId, x.WarehouseId });
                table.ForeignKey(
                    name: "FK_ProductStockLevels_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductStockLevels_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ProductCategories_ParentCategoryId",
            schema: "inv",
            table: "ProductCategories",
            column: "ParentCategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_Products_CategoryId",
            schema: "inv",
            table: "Products",
            column: "CategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_Products_Sku",
            schema: "inv",
            table: "Products",
            column: "Sku",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Products_UnitOfMeasureId",
            schema: "inv",
            table: "Products",
            column: "UnitOfMeasureId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductStockLevels_WarehouseId",
            schema: "inv",
            table: "ProductStockLevels",
            column: "WarehouseId");

        migrationBuilder.AddForeignKey(
            name: "FK_LendableUnits_Products_ProductId",
            schema: "inv",
            table: "LendableUnits",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Products",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_ProductBatches_Products_ProductId",
            schema: "inv",
            table: "ProductBatches",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Products",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_PurchaseOrderLines_Products_ProductId",
            schema: "inv",
            table: "PurchaseOrderLines",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Products",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_RetirementRequestItems_Products_ProductId",
            schema: "inv",
            table: "RetirementRequestItems",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Products",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_Stock_Products_ProductId",
            schema: "inv",
            table: "Stock",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Products",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_StockCountItems_Products_ProductId",
            schema: "inv",
            table: "StockCountItems",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Products",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_StockEntryItems_Products_ProductId",
            schema: "inv",
            table: "StockEntryItems",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Products",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_StockTransactions_Products_ProductId",
            schema: "inv",
            table: "StockTransactions",
            column: "ProductId",
            principalSchema: "inv",
            principalTable: "Products",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }
}
