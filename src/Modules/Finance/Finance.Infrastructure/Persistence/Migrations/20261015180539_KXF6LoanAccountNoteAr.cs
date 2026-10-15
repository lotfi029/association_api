using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>
/// KXF-6 (P4): data only, no model change. Corrects the note the D-LD-1 seeder stored in English on the loan fund's
/// seeded account to the Arabic one it writes now (<c>LoanFundAccountSeeder.SeededNoteAr</c>; the literals are
/// copied here, not referenced, so this migration never changes if the seeder's text does). An UPDATE, never a
/// delete (BR-007); it matches the exact old text, so a note an admin has since edited is left alone and a re-run is a
/// no-op. The seeder's idempotency never reads the note (it skips once the loan fund has any account), so this changes
/// nothing about seeding. Like every migration UPDATE it bypasses the audit interceptor - disclosed in PROGRESS KXF-6.
/// </summary>
public partial class KXF6LoanAccountNoteAr : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """UPDATE fin."FinancialAccounts" SET "Notes" = 'أُنشئ تلقائيًا مرة واحدة لأن صندوق القرض الحسن لم يكن له حساب.' WHERE "Notes" = 'D-LD-1: seeded once because the loan fund had no account.';""");

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """UPDATE fin."FinancialAccounts" SET "Notes" = 'D-LD-1: seeded once because the loan fund had no account.' WHERE "Notes" = 'أُنشئ تلقائيًا مرة واحدة لأن صندوق القرض الحسن لم يكن له حساب.';""");
}
