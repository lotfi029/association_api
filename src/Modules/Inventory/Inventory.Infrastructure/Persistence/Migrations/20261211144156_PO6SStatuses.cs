using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class PO6SStatuses : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // PO-6S: the BRD statuses only. Sent (2) is now InProgress (same value); KitchenApproved (7) goes back to
        // Draft (1) - it was "approved by the kitchen, not yet started", and there is no approval step any more (NOAPP).
        migrationBuilder.Sql("""
            UPDATE inv."PurchaseOrders" SET "Status" = 1 WHERE "Status" = 7;
            DO $po6s$
            BEGIN
                IF EXISTS (SELECT 1 FROM inv."PurchaseOrders" WHERE "Status" NOT BETWEEN 1 AND 6) THEN
                    RAISE EXCEPTION 'PO6SStatuses: a purchase order still has a status outside 1..6';
                END IF;
            END
            $po6s$;
            """);

        migrationBuilder.AddCheckConstraint(
            name: "CK_PurchaseOrders_Status",
            schema: "inv",
            table: "PurchaseOrders",
            sql: "\"Status\" BETWEEN 1 AND 6");
    }

    /// <inheritdoc />
    /// <remarks>The KitchenApproved rows moved to Draft are not moved back - they can't be told apart from other drafts.</remarks>
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropCheckConstraint(
            name: "CK_PurchaseOrders_Status",
            schema: "inv",
            table: "PurchaseOrders");
}
