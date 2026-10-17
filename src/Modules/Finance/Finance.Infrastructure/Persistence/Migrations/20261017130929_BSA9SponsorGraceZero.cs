using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>
/// BS-A9 (owner decision D1a): a month is late from its first day, so the global grace default goes 7 → 0 - only where it is
/// still the seeded 7 (an administrator's own value stays). Per-sponsor rows (<c>fin.SponsorSettings</c>) are admin choices
/// and are not touched. Data only; like every migration UPDATE it writes no <c>shared.audit_logs</c> row (disclosed, the KXF6
/// precedent).
/// </summary>
public partial class BSA9SponsorGraceZero : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""UPDATE fin."Settings" SET "Value" = '0', "Description" = 'D-FIN-17 + BS-A9 (D1a): days after the due date before an unpaid, started installment is late - 0 means late from the first day (a sponsor can override it).' WHERE "Key" = 'Finance.SponsorshipGraceDays' AND "Value" = '7';""");

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Deliberately nothing: a 0 here can't be told apart from an administrator's own 0, so it is never put back to 7.
    }
}
