using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KLFRemoveDestinations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Owner: destinations were never used. Stop if a row is there after all, rather than lose it.
        migrationBuilder.Sql("""
            DO $g$
            BEGIN
                IF EXISTS (SELECT 1 FROM kit."DistributionDestinations")
                   OR EXISTS (SELECT 1 FROM kit."MealDistributions" WHERE "Mode" = 3) THEN
                    RAISE EXCEPTION 'KLFRemoveDestinations: kit.DistributionDestinations or a destination distribution holds data - move it first';
                END IF;
            END
            $g$;
            """);

        // H1: an inactive default kitchen warehouse moves to an active listed one, so the store retirement can run.
        migrationBuilder.Sql("""
            DO $d$
            DECLARE next_id uuid;
            BEGIN
                IF EXISTS (SELECT 1 FROM kit."KitchenWarehouses" k JOIN inv."Warehouses" w ON w."Id" = k."WarehouseId"
                           WHERE k."IsDefault" AND k."IsActive" AND NOT w."IsActive") THEN
                    SELECT k."Id" INTO next_id FROM kit."KitchenWarehouses" k JOIN inv."Warehouses" w ON w."Id" = k."WarehouseId"
                    WHERE k."IsActive" AND w."IsActive" AND NOT k."IsDefault" ORDER BY k."SortOrder", k."Id" LIMIT 1;
                    IF next_id IS NOT NULL THEN
                        UPDATE kit."KitchenWarehouses" SET "IsDefault" = false, "UpdatedAtUtc" = now() WHERE "IsDefault";
                        UPDATE kit."KitchenWarehouses" SET "IsDefault" = true, "UpdatedAtUtc" = now() WHERE "Id" = next_id;
                    END IF;
                END IF;
            END
            $d$;
            """);

        migrationBuilder.DropTable(
            name: "DistributionDestinations",
            schema: "kit");

        migrationBuilder.DropIndex(
            name: "IX_MealDistributions_DestinationId",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_MealDistributions_Destination",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_MealDistributions_Mode",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropColumn(
            name: "DestinationId",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropColumn(
            name: "DestinationNameCopy",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.AddCheckConstraint(
            name: "CK_MealDistributions_Mode",
            schema: "kit",
            table: "MealDistributions",
            sql: "\"Mode\" IN (1, 2, 4)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_MealDistributions_Mode",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.AddColumn<Guid>(
            name: "DestinationId",
            schema: "kit",
            table: "MealDistributions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "DestinationNameCopy",
            schema: "kit",
            table: "MealDistributions",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "DistributionDestinations",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                Contact = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, collation: "ar_eg_icu"),
                Type = table.Column<byte>(type: "smallint", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DistributionDestinations", x => x.Id);
                table.CheckConstraint("CK_DistributionDestinations_Type", "\"Type\" BETWEEN 1 AND 5");
            });

        migrationBuilder.CreateIndex(
            name: "IX_MealDistributions_DestinationId",
            schema: "kit",
            table: "MealDistributions",
            column: "DestinationId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_MealDistributions_Destination",
            schema: "kit",
            table: "MealDistributions",
            sql: "\"Mode\" <> 3 OR \"DestinationNameCopy\" IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "CK_MealDistributions_Mode",
            schema: "kit",
            table: "MealDistributions",
            sql: "\"Mode\" BETWEEN 1 AND 4");
    }
}
