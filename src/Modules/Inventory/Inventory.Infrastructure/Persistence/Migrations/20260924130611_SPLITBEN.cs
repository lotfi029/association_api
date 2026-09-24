using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <summary>
/// split-sup-ben Phase 4, plan §4 (C3 migration layout). Contains ONLY the three cross-boundary
/// <c>DropForeignKey</c> calls Inventory's own remaining tables need - <c>DistributionItems</c>/
/// <c>Distributions</c>/<c>StockReturns</c> still reference <c>BeneficiaryNeeds</c>/<c>Beneficiaries</c>
/// by a bare <c>NeedId</c>/<c>BeneficiaryId</c> column, and D-SPL-6 forbids a foreign key between
/// schemas once <c>Beneficiaries</c> moves to its own. <b>Hand-edited</b>: the scaffolded migration
/// also proposed <c>DropTable</c> for <c>BeneficiaryNeeds</c>/<c>Beneficiaries</c>/<c>CaseTypes</c>/
/// <c>SocialStatuses</c> (removing the entities from this model, not the tables themselves, which
/// still exist in <c>inv</c> at this point) - all four deleted here. The tables move via
/// <c>InitialBen</c>'s own <c>ALTER TABLE ... SET SCHEMA</c>, never dropped and recreated.
/// <c>FK_BeneficiaryNeeds_Products_ProductId</c> is dropped by <c>InitialBen</c> too, not here - at
/// the moment this migration runs, <c>BeneficiaryNeeds</c> is still an `inv` table with both its
/// FKs intact.
/// </summary>
public partial class SPLITBEN : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_DistributionItems_BeneficiaryNeeds_NeedId",
            schema: "inv",
            table: "DistributionItems");

        migrationBuilder.DropForeignKey(
            name: "FK_Distributions_Beneficiaries_BeneficiaryId",
            schema: "inv",
            table: "Distributions");

        migrationBuilder.DropForeignKey(
            name: "FK_StockReturns_Beneficiaries_BeneficiaryId",
            schema: "inv",
            table: "StockReturns");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddForeignKey(
            name: "FK_DistributionItems_BeneficiaryNeeds_NeedId",
            schema: "inv",
            table: "DistributionItems",
            column: "NeedId",
            principalSchema: "inv",
            principalTable: "BeneficiaryNeeds",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_Distributions_Beneficiaries_BeneficiaryId",
            schema: "inv",
            table: "Distributions",
            column: "BeneficiaryId",
            principalSchema: "inv",
            principalTable: "Beneficiaries",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_StockReturns_Beneficiaries_BeneficiaryId",
            schema: "inv",
            table: "StockReturns",
            column: "BeneficiaryId",
            principalSchema: "inv",
            principalTable: "Beneficiaries",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }
}
