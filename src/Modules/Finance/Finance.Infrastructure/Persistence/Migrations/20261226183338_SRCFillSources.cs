using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>
/// Ticket 136 «المصدر»: <c>SRCTransactionSource</c> filled the old documents once, but the API before it still serves until deploy.sh
/// replaces it (and again after a rollback), and what it makes keeps the column default 6. So the same rules are a function,
/// <c>fin.fill_transaction_sources()</c>, which runs here and at every start (<c>TransactionSourceFill</c>).
/// <para>
/// It changes only documents still at 6 that carry a link, so one entered by hand and one already filled stay as they are: a
/// warehouse that joins or leaves «مخازن المطبخ» later moves nothing. A reversal at 6 takes its original's.
/// </para>
/// <para>
/// Then a WARNING counts the receipts and returns filled as the store's (1) that may have been the kitchen's: those with no Inventory
/// row left, and those whose warehouse is on no kitchen list now but was once (removing a warehouse from «مخازن المطبخ» deletes its
/// row, and <c>shared.audit_logs</c> keeps it). They are counted, never changed.
/// </para>
/// </summary>
public partial class _20261226183338_SRCFillSources : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION fin.fill_transaction_sources() RETURNS integer AS $$
            DECLARE
                changed integer;
                filled integer := 0;
            BEGIN
                -- The kitchen's receipts and returns first; what this leaves at 6 is decided by its links alone below.
                IF to_regclass('inv."StockDocuments"') IS NOT NULL AND to_regclass('inv."PurchaseOrders"') IS NOT NULL
                    AND to_regclass('inv."Warehouses"') IS NOT NULL AND to_regclass('kit."KitchenWarehouses"') IS NOT NULL THEN
                    WITH kitchen AS (
                        SELECT "WarehouseId" AS "Id" FROM kit."KitchenWarehouses" WHERE "IsActive"
                        UNION
                        SELECT "Id" FROM inv."Warehouses" WHERE "IsKitchenStore")
                    UPDATE fin."FinancialTransactions" t SET "Source" = 2
                    WHERE t."Source" = 6 AND t."SourceReceiptId" IS NOT NULL AND t."ReversesTransactionId" IS NULL
                      AND t."SourceSponsorshipDocumentId" IS NULL
                      AND (EXISTS (
                            SELECT 1 FROM inv."StockDocuments" d
                            WHERE d."Id" = t."SourceReceiptId"
                              AND (d."TargetWarehouseId" IN (SELECT "Id" FROM kitchen) OR d."SourceWarehouseId" IN (SELECT "Id" FROM kitchen)))
                        OR EXISTS (
                            SELECT 1 FROM inv."PurchaseOrders" p
                            WHERE p."Id" = t."SourcePurchaseOrderId"
                              AND (p."ExternalRefType" LIKE 'Kitchen%' OR p."WarehouseId" IN (SELECT "Id" FROM kitchen))));
                    GET DIAGNOSTICS changed = ROW_COUNT;
                    filled := filled + changed;
                END IF;

                UPDATE fin."FinancialTransactions" t SET "Source" = CASE
                    WHEN t."SourceSponsorshipDocumentId" IS NOT NULL THEN 4
                    WHEN t."SourceKitchenCostId" IS NOT NULL THEN 2
                    WHEN t."SourceReceiptId" IS NOT NULL THEN CASE WHEN t."KitchenId" IS NOT NULL THEN 2 ELSE 1 END
                    WHEN t."LoanId" IS NOT NULL THEN 5
                    ELSE 3 END
                WHERE t."Source" = 6 AND t."ReversesTransactionId" IS NULL
                  AND (num_nonnulls(t."SourceSponsorshipDocumentId", t."SourceKitchenCostId", t."SourceReceiptId", t."LoanId") > 0
                    OR EXISTS (SELECT 1 FROM fin."TransactionNeeds" n WHERE n."TransactionId" = t."Id"));
                GET DIAGNOSTICS changed = ROW_COUNT;
                filled := filled + changed;

                UPDATE fin."FinancialTransactions" r SET "Source" = o."Source"
                FROM fin."FinancialTransactions" o
                WHERE o."Id" = r."ReversesTransactionId" AND r."Source" = 6 AND o."Source" <> 6;
                GET DIAGNOSTICS changed = ROW_COUNT;
                RETURN filled + changed;
            END;
            $$ LANGUAGE plpgsql;
            """);
        // A DO block of its own: the idempotent script puts every statement inside a plpgsql block, where a bare SELECT is refused.
        migrationBuilder.Sql("DO $$ BEGIN PERFORM fin.fill_transaction_sources(); END; $$;");

        migrationBuilder.Sql(
            """
            DO $unsure$
            DECLARE
                no_row integer;
                was_kitchen integer;
            BEGIN
                IF to_regclass('inv."StockDocuments"') IS NULL OR to_regclass('inv."PurchaseOrders"') IS NULL
                    OR to_regclass('inv."Warehouses"') IS NULL OR to_regclass('kit."KitchenWarehouses"') IS NULL
                    OR to_regclass('shared.audit_logs') IS NULL THEN
                    RETURN;
                END IF;

                WITH kitchen AS (
                    SELECT "WarehouseId" AS "Id" FROM kit."KitchenWarehouses" WHERE "IsActive"
                    UNION
                    SELECT "Id" FROM inv."Warehouses" WHERE "IsKitchenStore"),
                was_listed AS MATERIALIZED (
                    SELECT (v.val ->> 'WarehouseId')::uuid AS "Id"
                    FROM shared.audit_logs a CROSS JOIN LATERAL (VALUES (a.old_values), (a.new_values)) v(val)
                    WHERE a.module = 'kit' AND a.entity_name = 'KitchenWarehouse' AND (v.val ->> 'WarehouseId') IS NOT NULL),
                store AS (
                    SELECT d."Id" IS NULL AND p."Id" IS NULL AS missing,
                           ARRAY[d."TargetWarehouseId", d."SourceWarehouseId", p."WarehouseId"] AS warehouses
                    FROM fin."FinancialTransactions" t
                    LEFT JOIN inv."StockDocuments" d ON d."Id" = t."SourceReceiptId"
                    LEFT JOIN inv."PurchaseOrders" p ON p."Id" = t."SourcePurchaseOrderId"
                    WHERE t."SourceReceiptId" IS NOT NULL AND t."Source" = 1 AND t."ReversesTransactionId" IS NULL)
                SELECT count(*) FILTER (WHERE s.missing),
                       count(*) FILTER (WHERE EXISTS (SELECT 1 FROM was_listed w WHERE w."Id" = ANY (s.warehouses))
                           AND NOT EXISTS (SELECT 1 FROM kitchen k WHERE k."Id" = ANY (s.warehouses)))
                INTO no_row, was_kitchen
                FROM store s;

                IF no_row > 0 OR was_kitchen > 0 THEN
                    RAISE WARNING 'transaction sources: receipts filled as store that may be kitchen: % with no Inventory row, % whose warehouse was taken off the kitchen list', no_row, was_kitchen;
                END IF;
            END $unsure$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS fin.fill_transaction_sources();");
}
