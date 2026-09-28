using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class FIX2PriceUnique : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // FIX-2 (B7): an existing duplicate active row (same product, kitchen, effective date) is deactivated before the
        // index is created - the newest one (CreatedAtUtc, then Id) stays active; nothing is deleted (BR-007). The dev
        // database had none (psql listing in PROGRESS); a UAT/production copy may.
        migrationBuilder.Sql("""
            UPDATE kit."IngredientPrices" p
            SET "IsActive" = false, "UpdatedAtUtc" = now()
            FROM (
                SELECT "Id", row_number() OVER (
                    PARTITION BY "ProductId", "KitchenId", "EffectiveFrom" ORDER BY "CreatedAtUtc" DESC, "Id" DESC) AS rn
                FROM kit."IngredientPrices"
                WHERE "IsActive"
            ) d
            WHERE p."Id" = d."Id" AND d.rn > 1;
            """);

        migrationBuilder.CreateIndex(
            name: "UX_IngredientPrices_Active",
            schema: "kit",
            table: "IngredientPrices",
            columns: new[] { "ProductId", "KitchenId", "EffectiveFrom" },
            unique: true,
            filter: "\"IsActive\"")
            .Annotation("Npgsql:NullsDistinct", false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropIndex(
            name: "UX_IngredientPrices_Active",
            schema: "kit",
            table: "IngredientPrices");
}
