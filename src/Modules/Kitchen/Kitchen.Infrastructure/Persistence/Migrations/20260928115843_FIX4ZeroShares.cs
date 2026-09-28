using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class FIX4ZeroShares : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        // FIX-4 (M3): FIX-2's release and its FIX2Costing backfill wrote no row for a zero share, and the readers took
        // "this order has no rows" to mean "pre-FIX-2, show the whole PO" - so an order on a shared PO that needed none of
        // a missing product was shown the whole PO. Add the missing 0 rows: for every order linked to a PO, and every
        // product that PO already has share rows for, a 0 row when the order has none of its own. Idempotent (NOT EXISTS);
        // a fresh database inserts nothing. Adds rows only - nothing is changed or deleted.
        migrationBuilder.Sql("""
            INSERT INTO kit."ProductionOrderPurchaseShares" ("Id", "ProductionOrderId", "PurchaseOrderId", "ProductId", "MissingQty", "IsActive", "CreatedAtUtc")
            SELECT gen_random_uuid(), o."Id", p.po_id, p.product_id, 0, true, now()
            FROM kit."ProductionOrders" o
            JOIN (SELECT DISTINCT s."PurchaseOrderId" AS po_id, s."ProductId" AS product_id
                  FROM kit."ProductionOrderPurchaseShares" s) p ON p.po_id = o."PurchaseOrderId"
            WHERE NOT EXISTS (SELECT 1 FROM kit."ProductionOrderPurchaseShares" x
                              WHERE x."ProductionOrderId" = o."Id" AND x."PurchaseOrderId" = p.po_id AND x."ProductId" = p.product_id);
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The 0 rows are data, harmless to the pre-FIX-4 readers; nothing to undo.
    }
}
