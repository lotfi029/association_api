using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class FIX2Costing : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "UnpricedCount",
            schema: "kit",
            table: "ProductionOrders",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<byte>(
            name: "EstimateSource",
            schema: "kit",
            table: "ProductionConsumption",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "EstimatedUnitValue",
            schema: "kit",
            table: "ProductionConsumption",
            type: "numeric(18,4)",
            precision: 18,
            scale: 4,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "ProductionOrderPurchaseShares",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ProductionOrderId = table.Column<Guid>(type: "uuid", nullable: false),
                PurchaseOrderId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                MissingQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionOrderPurchaseShares", x => x.Id);
                table.CheckConstraint("CK_ProductionOrderPurchaseShares_MissingQty", "\"MissingQty\" >= 0");
                table.ForeignKey(
                    name: "FK_ProductionOrderPurchaseShares_ProductionOrders_ProductionOr~",
                    column: x => x.ProductionOrderId,
                    principalSchema: "kit",
                    principalTable: "ProductionOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrderPurchaseShares_ProductionOrderId_PurchaseOrd~",
            schema: "kit",
            table: "ProductionOrderPurchaseShares",
            columns: new[] { "ProductionOrderId", "PurchaseOrderId", "ProductId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrderPurchaseShares_PurchaseOrderId",
            schema: "kit",
            table: "ProductionOrderPurchaseShares",
            column: "PurchaseOrderId");

        // FIX-2 (B2, rev R8): backfill every order already waiting on (or produced from) a purchase order with its share
        // of each PO line - the runtime rule (ProductionOrderPurchaseShare.Split): pro-rata by the order's own lines'
        // ActualQty for that product, rounded to 3 dp, the remainder on the last order (by Number); nothing needed →
        // everything on the last order. Reads inv."PurchaseOrderLines" as data (same database, no FK). A fresh
        // database has no PO-linked orders → 0 rows.
        // FIX-6 (N1, edited in place - this migration had run only on dev and the *_fresh databases, and dev passed its
        // own check): the last share is clamped at 0, any rounding overshoot comes off the other shares largest first
        // (never below 0), and zero shares are written (FIX-4 M3) - so the shares always add up to the line.
        // INV3 P7 (edited in place, a fresh-install fix - the second named exception for this file): on a fresh database the
        // Inventory chain runs first and INV3_P3_Engine renamed inv."PurchaseOrderLines"."ProductId" to "ItemId"; such a
        // database has no PO-linked order, so both statements run only while the column is still "ProductId" (a database
        // that applied this migration before INV3 - dev, production). Unchanged there.
        migrationBuilder.Sql("""
            DO $fix2$
            BEGIN
            IF EXISTS (SELECT 1 FROM information_schema.columns
                       WHERE table_schema = 'inv' AND table_name = 'PurchaseOrderLines' AND column_name = 'ProductId') THEN
            EXECUTE $q$
            WITH po_orders AS (
                SELECT o."Id" AS order_id, o."PurchaseOrderId" AS po_id, o."Number" AS number
                FROM kit."ProductionOrders" o
                WHERE o."PurchaseOrderId" IS NOT NULL
            ),
            need AS (
                SELECT po.order_id, po.po_id, po.number, pl."ProductId" AS product_id, pl."Quantity" AS po_qty,
                       COALESCE((SELECT sum(l."ActualQty") FROM kit."ProductionOrderLines" l
                                 WHERE l."OrderId" = po.order_id AND l."ProductId" = pl."ProductId"), 0) AS need
                FROM po_orders po
                JOIN inv."PurchaseOrderLines" pl ON pl."PurchaseOrderId" = po.po_id
            ),
            ranked AS (
                SELECT n.*,
                       sum(n.need) OVER (PARTITION BY n.po_id, n.product_id) AS total_need,
                       row_number() OVER (PARTITION BY n.po_id, n.product_id ORDER BY n.number DESC) AS rn_desc
                FROM need n
            ),
            raw AS (
                SELECT r.*, CASE WHEN r.rn_desc = 1 THEN 0
                                 WHEN r.total_need > 0 THEN round(r.po_qty * r.need / r.total_need, 3)
                                 ELSE 0 END AS raw_share
                FROM ranked r
            ),
            cut AS (
                -- FIX-6 (N1): rounding can make the others add up to more than the line (6 x 0.167 = 1.002 of 1). That
                -- overshoot comes off the others, largest share first (then by Number), never below 0.
                SELECT x.*,
                       GREATEST(0, sum(x.raw_share) OVER (PARTITION BY x.po_id, x.product_id) - x.po_qty) AS overshoot,
                       COALESCE(sum(x.raw_share) OVER (PARTITION BY x.po_id, x.product_id
                                                       ORDER BY x.rn_desc = 1, x.raw_share DESC, x.number
                                                       ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS prior
                FROM raw x
            ),
            kept AS (
                SELECT c.*, CASE WHEN c.rn_desc = 1 THEN 0
                                 ELSE c.raw_share - LEAST(c.raw_share, GREATEST(0, c.overshoot - c.prior)) END AS kept_share
                FROM cut c
            ),
            shares AS (
                -- FIX-6 (N1): the last order gets the remainder, clamped at 0 (the same rule as Split).
                SELECT k.order_id, k.po_id, k.product_id,
                       CASE WHEN k.rn_desc = 1 THEN GREATEST(0, k.po_qty - sum(k.kept_share) OVER (PARTITION BY k.po_id, k.product_id))
                            ELSE k.kept_share END AS share
                FROM kept k
            )
            INSERT INTO kit."ProductionOrderPurchaseShares" ("Id", "ProductionOrderId", "PurchaseOrderId", "ProductId", "MissingQty", "IsActive", "CreatedAtUtc")
            SELECT gen_random_uuid(), s.order_id, s.po_id, s.product_id, s.share, true, now()
            FROM shares s
            WHERE s.share >= 0
            $q$;
            END IF;
            END $fix2$;
            """);

        // The shares of every PO line with orders add up to the line's quantity (±0.001), or the migration fails.
        migrationBuilder.Sql("""
            DO $$
            DECLARE bad integer;
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                               WHERE table_schema = 'inv' AND table_name = 'PurchaseOrderLines' AND column_name = 'ProductId') THEN
                    RETURN; -- INV3 P7: a fresh database (see above) - nothing was backfilled, nothing to check.
                END IF;
                EXECUTE $q$
                SELECT count(*)
                FROM inv."PurchaseOrderLines" pl
                WHERE EXISTS (SELECT 1 FROM kit."ProductionOrders" o WHERE o."PurchaseOrderId" = pl."PurchaseOrderId")
                  AND abs(pl."Quantity" - COALESCE((SELECT sum(s."MissingQty") FROM kit."ProductionOrderPurchaseShares" s
                                                  WHERE s."PurchaseOrderId" = pl."PurchaseOrderId" AND s."ProductId" = pl."ProductId"), 0)) > 0.001
                $q$ INTO bad;
                IF bad > 0 THEN
                    RAISE EXCEPTION 'FIX2Costing backfill: % purchase-order lines whose shares do not add up', bad;
                END IF;
            END $$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ProductionOrderPurchaseShares",
            schema: "kit");

        migrationBuilder.DropColumn(
            name: "UnpricedCount",
            schema: "kit",
            table: "ProductionOrders");

        migrationBuilder.DropColumn(
            name: "EstimateSource",
            schema: "kit",
            table: "ProductionConsumption");

        migrationBuilder.DropColumn(
            name: "EstimatedUnitValue",
            schema: "kit",
            table: "ProductionConsumption");
    }
}
