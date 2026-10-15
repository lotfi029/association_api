using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KXFExtrasFollowUp : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // KXF-3 (L9): an extra whose kitchen does not exist would fail the FK below with a bare 23503 - say which.
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM kit."ProductionExtras" e WHERE NOT EXISTS (SELECT 1 FROM kit."Kitchens" k WHERE k."Id" = e."KitchenId")) THEN
                    RAISE EXCEPTION 'KXFExtrasFollowUp: kit.ProductionExtras has rows whose KitchenId is not in kit.Kitchens';
                END IF;
            END $$;
            """);

        migrationBuilder.AddForeignKey(
            name: "FK_ProductionExtras_Kitchens_KitchenId",
            schema: "kit",
            table: "ProductionExtras",
            column: "KitchenId",
            principalSchema: "kit",
            principalTable: "Kitchens",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropForeignKey(
            name: "FK_ProductionExtras_Kitchens_KitchenId",
            schema: "kit",
            table: "ProductionExtras");
}
