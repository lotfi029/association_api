using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <summary>FC A1: RENAMES ONLY - the family id <c>BeneficiaryId</c> → <c>FamilyId</c> on distributions and returns (the
/// <c>CK_Returns_DirectionParty</c> check follows the column; Postgres rewrites it).</summary>
public partial class FamilyRenameV1 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
        ALTER TABLE inv."Distributions" RENAME COLUMN "BeneficiaryId" TO "FamilyId";
        ALTER INDEX inv."IX_Distributions_BeneficiaryId" RENAME TO "IX_Distributions_FamilyId";
        ALTER TABLE inv."StockReturns" RENAME COLUMN "BeneficiaryId" TO "FamilyId";
        ALTER INDEX inv."IX_StockReturns_BeneficiaryId" RENAME TO "IX_StockReturns_FamilyId";
        """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
        ALTER INDEX inv."IX_StockReturns_FamilyId" RENAME TO "IX_StockReturns_BeneficiaryId";
        ALTER TABLE inv."StockReturns" RENAME COLUMN "FamilyId" TO "BeneficiaryId";
        ALTER INDEX inv."IX_Distributions_FamilyId" RENAME TO "IX_Distributions_BeneficiaryId";
        ALTER TABLE inv."Distributions" RENAME COLUMN "FamilyId" TO "BeneficiaryId";
        """);
}
