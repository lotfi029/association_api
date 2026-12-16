using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>REVIEW-2026-12 (M3): <c>FinancialTransactions.ProductionOrderId</c> is unmapped, never dropped - the column and its
/// values stay as history (BR-007). Both bodies are empty on purpose: only the model snapshot changes.</summary>
public partial class ReviewUnmapProductionOrderId : Migration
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
