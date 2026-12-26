using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>
/// Ticket 137. Data only, no model change. The three built-in purchase categories fit any fund (<c>AppliesTo</c> 0), the setting
/// <c>FinanceSeeder</c> writes now (the numbers are copied here, not referenced). The seeder skips a category that exists, so a
/// database that already has them gets it here; an empty one has no row to change and the seeder adds them later. Found by code
/// and <c>IsSystem</c>, and only a row with another setting is touched: a category the user made is never changed and a re-run is
/// a no-op. No document is changed: a draft already waiting keeps the category it has, which now fits its fund.
/// </summary>
public partial class _20261226135144_PurchaseCategoriesAnyFund : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            UPDATE fin."TransactionCategories" SET "AppliesTo" = 0
            WHERE "Code" IN ('STORE-PURCH', 'KITCHEN-PURCH', 'KITCHEN-OTHER') AND "IsSystem" AND "AppliesTo" <> 0;
            """);

    /// <summary>The settings the seeder wrote before: the store's on the General fund (1), the kitchen's two on the Kitchen fund (2).</summary>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            UPDATE fin."TransactionCategories" SET "AppliesTo" = CASE "Code" WHEN 'STORE-PURCH' THEN 1 ELSE 2 END
            WHERE "Code" IN ('STORE-PURCH', 'KITCHEN-PURCH', 'KITCHEN-OTHER') AND "IsSystem"
              AND "AppliesTo" <> CASE "Code" WHEN 'STORE-PURCH' THEN 1 ELSE 2 END;
            """);
}
