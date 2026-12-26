using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>
/// Data only, no model change. Renames the two built-in categories of a posted count or bank-check difference (codes
/// RECON-IN and RECON-OUT) from «فروق تسوية» to «تسوية فرق», the name <c>FinanceSeeder</c> writes now (the literals are copied
/// here, not referenced, so this migration never changes if the seeder does). Only a row that still has the exact old name
/// is touched, so a re-run is a no-op. IX_TransactionCategories_Direction_NameAr is unique with no filter: a row is left as
/// it is when any other category of its direction, active or not, already has the new name. The seeder matches by code, so
/// it adds nothing on either database.
/// </summary>
public partial class _20261226101130_RenameReconciliationDifferenceCategories : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            UPDATE fin."TransactionCategories" c SET "NameAr" = 'تسوية فرق'
            WHERE c."Code" IN ('RECON-IN', 'RECON-OUT') AND c."NameAr" = 'فروق تسوية'
              AND NOT EXISTS (
                SELECT 1 FROM fin."TransactionCategories" o
                WHERE o."Id" <> c."Id" AND o."Direction" = c."Direction" AND o."NameAr" = 'تسوية فرق');
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            UPDATE fin."TransactionCategories" c SET "NameAr" = 'فروق تسوية'
            WHERE c."Code" IN ('RECON-IN', 'RECON-OUT') AND c."NameAr" = 'تسوية فرق'
              AND NOT EXISTS (
                SELECT 1 FROM fin."TransactionCategories" o
                WHERE o."Id" <> c."Id" AND o."Direction" = c."Direction" AND o."NameAr" = 'فروق تسوية');
            """);
}
