using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <summary>REVIEW-2026-12 (M3): the KD-3 kitchen-approval and KL-A3 sent-for-approval columns of <c>PurchaseOrders</c> are
/// unmapped, never dropped - they stay as history (BR-007). Both bodies are empty on purpose: only the model snapshot changes.</summary>
public partial class ReviewUnmapPurchaseOrderApproval : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Unmap only: nothing to run.
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Unmap only: nothing to run.
    }
}
