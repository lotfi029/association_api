using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <summary>
/// ITEM-ATTR (owner decision 2026-11-18): document attachments are optional. The signed lending pledge was seeded as
/// required, and the proof on a stock issue could have been turned on; both are now off unless an administrator turns it on again in the settings page. Data only - the row is
/// corrected, never deleted (BR-007). Down puts back only the pledge's old default (the proof's earlier value is not known).
/// </summary>
public partial class ItemAttrOptionalPledge : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            UPDATE inv."Settings" SET "Value" = 'false' WHERE "Key" = 'Lending.PledgeRequired' AND "Value" = 'true';
            UPDATE inv."Settings" SET "Value" = 'false' WHERE "Key" = 'Inventory.RequireDistributionProof' AND "Value" = 'true';
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            UPDATE inv."Settings" SET "Value" = 'true' WHERE "Key" = 'Lending.PledgeRequired' AND "Value" = 'false';
            """);
}
