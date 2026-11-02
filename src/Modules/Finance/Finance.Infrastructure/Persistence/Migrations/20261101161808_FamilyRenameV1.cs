using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>FC A1 (FAMILY-MODULE-PLAN §3, schema v5 §7): RENAMES ONLY - the family id <c>BeneficiaryId</c> → <c>FamilyId</c> FIRST, then the
/// person <c>MemberId</c> → <c>BeneficiaryId</c> (the freed name). No data moves; per-table row counts are proved unchanged.</summary>
public partial class FamilyRenameV1 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
        ALTER TABLE fin."Sponsorships" RENAME COLUMN "BeneficiaryId" TO "FamilyId";
        ALTER INDEX fin."IX_Sponsorships_BeneficiaryId" RENAME TO "IX_Sponsorships_FamilyId";
        ALTER TABLE fin."Sponsorships" RENAME COLUMN "MemberId" TO "BeneficiaryId";
        ALTER INDEX fin."IX_Sponsorships_MemberId" RENAME TO "IX_Sponsorships_BeneficiaryId";
        ALTER TABLE fin."SponsorshipEvents" RENAME COLUMN "FromBeneficiaryId" TO "FromFamilyId";
        ALTER TABLE fin."SponsorshipEvents" RENAME COLUMN "ToBeneficiaryId" TO "ToFamilyId";
        ALTER TABLE fin."SponsorshipEvents" RENAME COLUMN "MemberId" TO "BeneficiaryId";
        ALTER TABLE fin."Borrowers" RENAME COLUMN "BeneficiaryId" TO "FamilyId";
        ALTER INDEX fin."IX_Borrowers_BeneficiaryId" RENAME TO "IX_Borrowers_FamilyId";
        ALTER TABLE fin."FinancialTransactions" RENAME COLUMN "PayeeBeneficiaryId" TO "PayeeFamilyId";
        """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
        ALTER TABLE fin."FinancialTransactions" RENAME COLUMN "PayeeFamilyId" TO "PayeeBeneficiaryId";
        ALTER INDEX fin."IX_Borrowers_FamilyId" RENAME TO "IX_Borrowers_BeneficiaryId";
        ALTER TABLE fin."Borrowers" RENAME COLUMN "FamilyId" TO "BeneficiaryId";
        ALTER TABLE fin."SponsorshipEvents" RENAME COLUMN "BeneficiaryId" TO "MemberId";
        ALTER TABLE fin."SponsorshipEvents" RENAME COLUMN "ToFamilyId" TO "ToBeneficiaryId";
        ALTER TABLE fin."SponsorshipEvents" RENAME COLUMN "FromFamilyId" TO "FromBeneficiaryId";
        ALTER INDEX fin."IX_Sponsorships_BeneficiaryId" RENAME TO "IX_Sponsorships_MemberId";
        ALTER TABLE fin."Sponsorships" RENAME COLUMN "BeneficiaryId" TO "MemberId";
        ALTER INDEX fin."IX_Sponsorships_FamilyId" RENAME TO "IX_Sponsorships_BeneficiaryId";
        ALTER TABLE fin."Sponsorships" RENAME COLUMN "FamilyId" TO "BeneficiaryId";
        """);
}
