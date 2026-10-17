using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <summary>
/// BS-A2 (changes #7, #8). Hand-ordered so no beneficiary loses its case type:
/// <list type="number">
/// <item>the link table <c>BeneficiaryCaseTypes</c> is created and EVERY existing <c>Beneficiaries.CaseTypeId</c> is copied
/// into it, BEFORE the column is dropped;</item>
/// <item><c>BeneficiaryPriorities</c> is created and seeded «عالية 1 / متوسطة 2 / منخفضة 3» (fixed ids);</item>
/// <item><c>Beneficiaries.PriorityId</c> is added NULL for every existing row - nothing is guessed.</item>
/// </list>
/// Down copies each beneficiary's lowest case-type id back into a NOT NULL <c>CaseTypeId</c> and drops the new tables.
/// </summary>
public partial class BSPriorityAndCaseTypes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BeneficiaryCaseTypes",
            schema: "ben",
            columns: table => new
            {
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: false),
                CaseTypeId = table.Column<Guid>(type: "uuid", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BeneficiaryCaseTypes", x => new { x.BeneficiaryId, x.CaseTypeId });
                table.ForeignKey(
                    name: "FK_BeneficiaryCaseTypes_Beneficiaries_BeneficiaryId",
                    column: x => x.BeneficiaryId,
                    principalSchema: "ben",
                    principalTable: "Beneficiaries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BeneficiaryCaseTypes_CaseTypes_CaseTypeId",
                    column: x => x.CaseTypeId,
                    principalSchema: "ben",
                    principalTable: "CaseTypes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_BeneficiaryCaseTypes_CaseTypeId",
            schema: "ben",
            table: "BeneficiaryCaseTypes",
            column: "CaseTypeId");

        // Every beneficiary keeps exactly its old case type.
        migrationBuilder.Sql("""
            INSERT INTO ben."BeneficiaryCaseTypes" ("BeneficiaryId", "CaseTypeId")
            SELECT "Id", "CaseTypeId" FROM ben."Beneficiaries";
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_Beneficiaries_CaseTypes_CaseTypeId",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropIndex(
            name: "IX_Beneficiaries_CaseTypeId",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropColumn(
            name: "CaseTypeId",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.CreateTable(
            name: "BeneficiaryPriorities",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                Rank = table.Column<int>(type: "integer", nullable: false),
                ColorToken = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table => table.PrimaryKey("PK_BeneficiaryPriorities", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "UX_BeneficiaryPriorities_Rank",
            schema: "ben",
            table: "BeneficiaryPriorities",
            column: "Rank",
            unique: true);

        // Default A1: the seeded levels (renamable, re-rankable, deactivatable - never deleted).
        migrationBuilder.Sql("""
            INSERT INTO ben."BeneficiaryPriorities" ("Id", "NameAr", "Rank", "ColorToken", "IsActive", "CreatedAtUtc") VALUES
              ('01a14800-0000-7000-8000-000000000001', 'عالية', 1, 'danger', true, now()),
              ('01a14800-0000-7000-8000-000000000002', 'متوسطة', 2, 'warning', true, now()),
              ('01a14800-0000-7000-8000-000000000003', 'منخفضة', 3, 'success', true, now());
            """);

        migrationBuilder.AddColumn<Guid>(
            name: "PriorityId",
            schema: "ben",
            table: "Beneficiaries",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Beneficiaries_PriorityId",
            schema: "ben",
            table: "Beneficiaries",
            column: "PriorityId");

        migrationBuilder.AddForeignKey(
            name: "FK_Beneficiaries_BeneficiaryPriorities_PriorityId",
            schema: "ben",
            table: "Beneficiaries",
            column: "PriorityId",
            principalSchema: "ben",
            principalTable: "BeneficiaryPriorities",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Beneficiaries_BeneficiaryPriorities_PriorityId",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropIndex(
            name: "IX_Beneficiaries_PriorityId",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropColumn(
            name: "PriorityId",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropTable(
            name: "BeneficiaryPriorities",
            schema: "ben");

        migrationBuilder.AddColumn<Guid>(
            name: "CaseTypeId",
            schema: "ben",
            table: "Beneficiaries",
            type: "uuid",
            nullable: true);

        // Back to one case type: the lowest id the beneficiary holds.
        migrationBuilder.Sql("""
            UPDATE ben."Beneficiaries" b SET "CaseTypeId" = l.first
            FROM (SELECT "BeneficiaryId", (array_agg("CaseTypeId" ORDER BY "CaseTypeId"))[1] AS first
                  FROM ben."BeneficiaryCaseTypes" GROUP BY "BeneficiaryId") l
            WHERE l."BeneficiaryId" = b."Id";
            ALTER TABLE ben."Beneficiaries" ALTER COLUMN "CaseTypeId" SET NOT NULL;
            """);

        migrationBuilder.CreateIndex(
            name: "IX_Beneficiaries_CaseTypeId",
            schema: "ben",
            table: "Beneficiaries",
            column: "CaseTypeId");

        migrationBuilder.AddForeignKey(
            name: "FK_Beneficiaries_CaseTypes_CaseTypeId",
            schema: "ben",
            table: "Beneficiaries",
            column: "CaseTypeId",
            principalSchema: "ben",
            principalTable: "CaseTypes",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.DropTable(
            name: "BeneficiaryCaseTypes",
            schema: "ben");
    }
}
