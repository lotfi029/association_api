using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <summary>NWF N1 (03-schema "Migration" step 1): need lines are gone, so <c>Lendings.NeedLineId</c> is set to null and no
/// longer written. Before it is cleared, the health flag it gave the purpose (LR-FIX-1/2, D15) is kept on the lending as
/// <c>PurposeIsSensitive</c>: a lending on a line under a sensitive root, or on a line that no longer exists (LR-FIX-3, fail
/// closed), keeps its purpose and pledge hidden without Members.Health. Runs before the Beneficiaries migration (SchemaOrder)
/// while <c>ben.NeedLines</c> still exists; on a fresh database there is no <c>ben</c> yet and no lending to mark.</summary>
public partial class _20261220214122_NwfN1ClearLendingNeedLines : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "PurposeIsSensitive",
            schema: "inv",
            table: "Lendings",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.Sql("""
            DO $nwf$
            BEGIN
                IF to_regclass('ben."NeedLines"') IS NOT NULL THEN
                    UPDATE inv."Lendings" l
                    SET "PurposeIsSensitive" = TRUE
                    WHERE l."NeedLineId" IS NOT NULL
                      AND NOT EXISTS (
                          SELECT 1
                          FROM ben."NeedLines" nl
                          JOIN ben."Needs" n ON n."Id" = nl."NeedId"
                          JOIN ben."NeedCategories" c ON c."Id" = n."CategoryId"
                          WHERE nl."Id" = l."NeedLineId" AND NOT c."IsSensitive");
                END IF;
            END
            $nwf$;
            UPDATE inv."Lendings" SET "NeedLineId" = NULL WHERE "NeedLineId" IS NOT NULL;
            """);
    }

    /// <inheritdoc />
    /// <remarks>The cleared need-line ids cannot come back (the lines are dropped by the Beneficiaries migration).</remarks>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(
            name: "PurposeIsSensitive",
            schema: "inv",
            table: "Lendings");
}
