using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261221115947_NwfN2NeedLinks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "NeedId",
            schema: "inv",
            table: "StockDocumentItems",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "NeedId",
            schema: "inv",
            table: "Lendings",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "PurchaseOrderNeeds",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                PurchaseOrderLineId = table.Column<Guid>(type: "uuid", nullable: false),
                NeedId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                CreatedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PurchaseOrderNeeds", x => x.Id);
                table.CheckConstraint("CK_PurchaseOrderNeeds_Quantity", "\"Quantity\" > 0");
                table.ForeignKey(
                    name: "FK_PurchaseOrderNeeds_PurchaseOrderLines_PurchaseOrderLineId",
                    column: x => x.PurchaseOrderLineId,
                    principalSchema: "inv",
                    principalTable: "PurchaseOrderLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_StockDocumentItems_NeedId",
            schema: "inv",
            table: "StockDocumentItems",
            column: "NeedId",
            filter: "\"NeedId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "UX_Lendings_LiveNeed",
            schema: "inv",
            table: "Lendings",
            column: "NeedId",
            unique: true,
            filter: "\"NeedId\" IS NOT NULL AND \"Status\" <> 5");

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrderNeeds_NeedId",
            schema: "inv",
            table: "PurchaseOrderNeeds",
            column: "NeedId");

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrderNeeds_PurchaseOrderLineId_NeedId",
            schema: "inv",
            table: "PurchaseOrderNeeds",
            columns: new[] { "PurchaseOrderLineId", "NeedId" },
            unique: true);

        // NWF (03-schema): which needs a PO bought for is history - insert-only (row + TRUNCATE trigger, REVOKE).
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION inv.purchase_order_needs_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION '% is insert-only (NWF 03-schema)', TG_TABLE_NAME;
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_purchase_order_needs_immutable
            BEFORE UPDATE OR DELETE ON inv."PurchaseOrderNeeds"
            FOR EACH ROW EXECUTE FUNCTION inv.purchase_order_needs_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_purchase_order_needs_no_truncate
            BEFORE TRUNCATE ON inv."PurchaseOrderNeeds"
            FOR EACH STATEMENT EXECUTE FUNCTION inv.purchase_order_needs_immutable();
            """);
        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON inv.\"PurchaseOrderNeeds\" FROM PUBLIC;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PurchaseOrderNeeds",
            schema: "inv");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS inv.purchase_order_needs_immutable();");

        migrationBuilder.DropIndex(
            name: "IX_StockDocumentItems_NeedId",
            schema: "inv",
            table: "StockDocumentItems");

        migrationBuilder.DropIndex(
            name: "UX_Lendings_LiveNeed",
            schema: "inv",
            table: "Lendings");

        migrationBuilder.DropColumn(
            name: "NeedId",
            schema: "inv",
            table: "StockDocumentItems");

        migrationBuilder.DropColumn(
            name: "NeedId",
            schema: "inv",
            table: "Lendings");
    }
}
