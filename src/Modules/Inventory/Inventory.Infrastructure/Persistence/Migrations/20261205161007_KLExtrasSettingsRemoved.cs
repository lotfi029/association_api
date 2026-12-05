using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KLExtrasSettingsRemoved : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        // Plan A1 / Q2: kitchen extras need no approval, so the two approval-limit settings go (owner-directed data removal).
        migrationBuilder.Sql("""DELETE FROM inv."Settings" WHERE "Key" IN ('Kitchen.ExtraApprovalLimit', 'Kitchen.ExtraApprovalPercent');""");

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Nothing to restore: the settings are no longer read (the seeder no longer seeds them).
    }
}
