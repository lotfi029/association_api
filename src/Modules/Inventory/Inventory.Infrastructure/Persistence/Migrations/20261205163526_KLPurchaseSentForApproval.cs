using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KLPurchaseSentForApproval : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "SentForApprovalAtUtc",
            schema: "inv",
            table: "PurchaseOrders",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SentForApprovalByEmployeeId",
            schema: "inv",
            table: "PurchaseOrders",
            type: "uuid",
            nullable: true);

        // KL-A3 (Q4): kitchen drafts that already existed keep waiting for finance, as before the mark.
        migrationBuilder.Sql(
            "UPDATE inv.\"PurchaseOrders\" SET \"SentForApprovalAtUtc\" = \"CreatedAtUtc\" " +
            "WHERE \"Source\" <> 1 AND \"Status\" IN (1, 7) AND \"SentForApprovalAtUtc\" IS NULL;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "SentForApprovalAtUtc",
            schema: "inv",
            table: "PurchaseOrders");

        migrationBuilder.DropColumn(
            name: "SentForApprovalByEmployeeId",
            schema: "inv",
            table: "PurchaseOrders");
    }
}
