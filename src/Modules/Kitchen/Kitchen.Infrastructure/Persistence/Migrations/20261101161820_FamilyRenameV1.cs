using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <summary>FC A1: RENAMES ONLY - the family id <c>BeneficiaryId</c> → <c>FamilyId</c> on meal lines (the check constraint keeps its name
/// and follows the column).</summary>
public partial class FamilyRenameV1 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
        ALTER TABLE kit."MealDistributionLines" RENAME COLUMN "BeneficiaryId" TO "FamilyId";
        ALTER INDEX kit."IX_MealDistributionLines_BeneficiaryId" RENAME TO "IX_MealDistributionLines_FamilyId";
        """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
        ALTER INDEX kit."IX_MealDistributionLines_FamilyId" RENAME TO "IX_MealDistributionLines_BeneficiaryId";
        ALTER TABLE kit."MealDistributionLines" RENAME COLUMN "FamilyId" TO "BeneficiaryId";
        """);
}
