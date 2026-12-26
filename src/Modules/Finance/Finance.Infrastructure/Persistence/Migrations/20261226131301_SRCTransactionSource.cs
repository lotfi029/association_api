using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>
/// Ticket 136 «المصدر»: <c>FinancialTransactions.Source</c> (the numbers of <c>TransactionSource</c>, copied here as literals), and
/// the old documents filled from the links they already carry, first match wins: a sponsorship document (4), a kitchen cost (2),
/// a vendor receipt or return (kitchen 2, store 1), a loan (5), a needs expense (3), else entered by hand (6). A reversal then
/// takes its original's.
/// <para>
/// A receipt or return is the kitchen's by the same rule new ones follow (<c>IPurchaseOrderDirectory.IsForKitchenAsync</c>): its
/// order was raised by production, or its own or its order's warehouse is a kitchen one, never by its fund. The old
/// <c>KitchenId</c> of the document (unmapped since PNK, kept as history) says the same for receipts whose Inventory rows the V3
/// reset removed. A receipt with neither that nor any Inventory row can't be told apart and counts as the store's (1).
/// </para>
/// <para>
/// The Inventory and Kitchen scripts run before this one (<c>MIGRATION_CONTEXTS</c>), so their tables are there, empty on a fresh
/// database. The guard only covers Finance migrated on its own. The column keeps the default 6: the API version still running
/// while this is applied doesn't know the column and must be able to insert.
/// </para>
/// </summary>
public partial class _20261226131301_SRCTransactionSource : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte>(
            name: "Source",
            schema: "fin",
            table: "FinancialTransactions",
            type: "smallint",
            nullable: false,
            defaultValue: (byte)6);

        migrationBuilder.Sql(
            """
            DO $src$
            BEGIN
                UPDATE fin."FinancialTransactions" t SET "Source" = CASE
                    WHEN t."SourceSponsorshipDocumentId" IS NOT NULL THEN 4
                    WHEN t."SourceKitchenCostId" IS NOT NULL THEN 2
                    WHEN t."SourceReceiptId" IS NOT NULL THEN CASE WHEN t."KitchenId" IS NOT NULL THEN 2 ELSE 1 END
                    WHEN t."LoanId" IS NOT NULL THEN 5
                    WHEN EXISTS (SELECT 1 FROM fin."TransactionNeeds" n WHERE n."TransactionId" = t."Id") THEN 3
                    ELSE 6 END
                WHERE t."ReversesTransactionId" IS NULL;

                IF to_regclass('inv."StockDocuments"') IS NOT NULL AND to_regclass('inv."PurchaseOrders"') IS NOT NULL
                    AND to_regclass('inv."Warehouses"') IS NOT NULL AND to_regclass('kit."KitchenWarehouses"') IS NOT NULL THEN
                    WITH kitchen AS (
                        SELECT "WarehouseId" AS "Id" FROM kit."KitchenWarehouses" WHERE "IsActive"
                        UNION
                        SELECT "Id" FROM inv."Warehouses" WHERE "IsKitchenStore")
                    UPDATE fin."FinancialTransactions" t SET "Source" = 2
                    WHERE t."SourceReceiptId" IS NOT NULL AND t."Source" = 1 AND t."ReversesTransactionId" IS NULL
                      AND (EXISTS (
                            SELECT 1 FROM inv."StockDocuments" d
                            WHERE d."Id" = t."SourceReceiptId"
                              AND (d."TargetWarehouseId" IN (SELECT "Id" FROM kitchen) OR d."SourceWarehouseId" IN (SELECT "Id" FROM kitchen)))
                        OR EXISTS (
                            SELECT 1 FROM inv."PurchaseOrders" p
                            WHERE p."Id" = t."SourcePurchaseOrderId"
                              AND (p."ExternalRefType" LIKE 'Kitchen%' OR p."WarehouseId" IN (SELECT "Id" FROM kitchen))));
                END IF;

                UPDATE fin."FinancialTransactions" r SET "Source" = o."Source"
                FROM fin."FinancialTransactions" o
                WHERE o."Id" = r."ReversesTransactionId";
            END $src$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn(
            name: "Source",
            schema: "fin",
            table: "FinancialTransactions");
}
