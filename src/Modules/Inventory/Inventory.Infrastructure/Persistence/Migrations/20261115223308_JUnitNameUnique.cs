using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class JUnitNameUnique : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        // J (D-8, R8): a unit's name is unique after trimming, folding inner spaces and case. Existing duplicates are resolved
        // first: in each group the oldest keeps its name, the others get « (2)», « (3)» … in creation order (listed in PROGRESS).
        // One-way for data (R12).
        migrationBuilder.Sql("""
        WITH g AS (
            SELECT "Id", row_number() OVER (
                PARTITION BY lower(regexp_replace(btrim("NameAr"), '\s+', ' ', 'g')) ORDER BY "CreatedAtUtc", "Id") AS rn
            FROM inv."UnitsOfMeasure")
        UPDATE inv."UnitsOfMeasure" u SET "NameAr" = btrim(u."NameAr") || ' (' || g.rn || ')'
        FROM g WHERE u."Id" = g."Id" AND g.rn > 1;

        CREATE UNIQUE INDEX "UX_UnitsOfMeasure_NameNormalized"
            ON inv."UnitsOfMeasure" (lower(regexp_replace(btrim("NameAr"), '\s+', ' ', 'g')));
        """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""DROP INDEX IF EXISTS inv."UX_UnitsOfMeasure_NameNormalized";""");
}
