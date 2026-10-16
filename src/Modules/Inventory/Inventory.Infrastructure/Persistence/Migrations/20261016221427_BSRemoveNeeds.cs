using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class BSRemoveNeeds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // BS-A1: the Needs feature is removed (owner-approved data loss): its distribution-line link, the entitlement
        // override reason, and its one setting. Down recreates the structure, empty; the setting is not re-seeded.
        migrationBuilder.Sql("DELETE FROM inv.\"Settings\" WHERE \"Key\" = 'Inventory.NeedPeriodAnchor';");

        migrationBuilder.DropIndex(
            name: "IX_DistributionItems_NeedId",
            schema: "inv",
            table: "DistributionItems");

        migrationBuilder.DropColumn(
            name: "EntitlementOverrideReason",
            schema: "inv",
            table: "Distributions");

        migrationBuilder.DropColumn(
            name: "NeedId",
            schema: "inv",
            table: "DistributionItems");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "EntitlementOverrideReason",
            schema: "inv",
            table: "Distributions",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "NeedId",
            schema: "inv",
            table: "DistributionItems",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_DistributionItems_NeedId",
            schema: "inv",
            table: "DistributionItems",
            column: "NeedId");
    }
}
