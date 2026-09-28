using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SESeasons : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "SeasonId",
            schema: "kit",
            table: "ProductionPlans",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SeasonId",
            schema: "kit",
            table: "ProductionOrders",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SeasonId",
            schema: "kit",
            table: "MealWaste",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SeasonId",
            schema: "kit",
            table: "MealDistributions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SeasonId",
            schema: "kit",
            table: "MealBatches",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SeasonId",
            schema: "kit",
            table: "MaterialWriteOffs",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SeasonId",
            schema: "kit",
            table: "MaterialRequests",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SeasonId",
            schema: "kit",
            table: "KitchenMaterialReturns",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SeasonId",
            schema: "kit",
            table: "KitchenDeliveries",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Seasons",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                ClosedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ClosedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                CloseNotes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Seasons", x => x.Id);
                table.CheckConstraint("CK_Seasons_Dates", "\"EndDate\" >= \"StartDate\"");
                table.ForeignKey(
                    name: "FK_Seasons_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SeasonSponsors",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                Role = table.Column<byte>(type: "smallint", nullable: false),
                ContributionAr = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true, collation: "ar_eg_icu"),
                PledgedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SeasonSponsors", x => x.Id);
                table.ForeignKey(
                    name: "FK_SeasonSponsors_Seasons_SeasonId",
                    column: x => x.SeasonId,
                    principalSchema: "kit",
                    principalTable: "Seasons",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ProductionPlans_SeasonId",
            schema: "kit",
            table: "ProductionPlans",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrders_SeasonId",
            schema: "kit",
            table: "ProductionOrders",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_MealWaste_SeasonId",
            schema: "kit",
            table: "MealWaste",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_MealDistributions_SeasonId",
            schema: "kit",
            table: "MealDistributions",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_MealBatches_SeasonId",
            schema: "kit",
            table: "MealBatches",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_MaterialWriteOffs_SeasonId",
            schema: "kit",
            table: "MaterialWriteOffs",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_MaterialRequests_SeasonId",
            schema: "kit",
            table: "MaterialRequests",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenMaterialReturns_SeasonId",
            schema: "kit",
            table: "KitchenMaterialReturns",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenDeliveries_SeasonId",
            schema: "kit",
            table: "KitchenDeliveries",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_Seasons_Code",
            schema: "kit",
            table: "Seasons",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Seasons_KitchenId",
            schema: "kit",
            table: "Seasons",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "UX_Seasons_Kitchen_Active",
            schema: "kit",
            table: "Seasons",
            column: "KitchenId",
            unique: true,
            filter: "\"Status\" = 2");

        migrationBuilder.CreateIndex(
            name: "IX_SeasonSponsors_SeasonId_SupplierId_Role",
            schema: "kit",
            table: "SeasonSponsors",
            columns: new[] { "SeasonId", "SupplierId", "Role" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SeasonSponsors_SupplierId",
            schema: "kit",
            table: "SeasonSponsors",
            column: "SupplierId");

        migrationBuilder.AddForeignKey(
            name: "FK_KitchenDeliveries_Seasons_SeasonId",
            schema: "kit",
            table: "KitchenDeliveries",
            column: "SeasonId",
            principalSchema: "kit",
            principalTable: "Seasons",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_KitchenMaterialReturns_Seasons_SeasonId",
            schema: "kit",
            table: "KitchenMaterialReturns",
            column: "SeasonId",
            principalSchema: "kit",
            principalTable: "Seasons",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_MaterialRequests_Seasons_SeasonId",
            schema: "kit",
            table: "MaterialRequests",
            column: "SeasonId",
            principalSchema: "kit",
            principalTable: "Seasons",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_MaterialWriteOffs_Seasons_SeasonId",
            schema: "kit",
            table: "MaterialWriteOffs",
            column: "SeasonId",
            principalSchema: "kit",
            principalTable: "Seasons",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_MealBatches_Seasons_SeasonId",
            schema: "kit",
            table: "MealBatches",
            column: "SeasonId",
            principalSchema: "kit",
            principalTable: "Seasons",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_MealDistributions_Seasons_SeasonId",
            schema: "kit",
            table: "MealDistributions",
            column: "SeasonId",
            principalSchema: "kit",
            principalTable: "Seasons",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_MealWaste_Seasons_SeasonId",
            schema: "kit",
            table: "MealWaste",
            column: "SeasonId",
            principalSchema: "kit",
            principalTable: "Seasons",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_ProductionOrders_Seasons_SeasonId",
            schema: "kit",
            table: "ProductionOrders",
            column: "SeasonId",
            principalSchema: "kit",
            principalTable: "Seasons",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_ProductionPlans_Seasons_SeasonId",
            schema: "kit",
            table: "ProductionPlans",
            column: "SeasonId",
            principalSchema: "kit",
            principalTable: "Seasons",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        // SE-A1 (N1): SEA_0001 numbering, like every other kit document sequence.
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS kit.sea_number_seq START WITH 1 INCREMENT BY 1;");

        // SE-A1 (N3 backfill): one «موسم سابق» per existing kitchen - Active if the kitchen is active,
        // Closed (closed now, note 'migrated') if not - starting on the kitchen's own creation date (Cairo),
        // planned end = the migration day. Numbered in kitchen creation order.
        migrationBuilder.Sql(@"
INSERT INTO kit.""Seasons"" (""Id"", ""Code"", ""NameAr"", ""KitchenId"", ""StartDate"", ""EndDate"", ""Status"", ""ClosedAtUtc"", ""ClosedByEmployeeId"", ""CloseNotes"", ""IsActive"", ""CreatedAtUtc"", ""UpdatedAtUtc"")
SELECT gen_random_uuid(),
       'SEA_' || lpad(nextval('kit.sea_number_seq')::text, 4, '0'),
       'موسم سابق',
       k.""Id"",
       (k.""CreatedAtUtc"" AT TIME ZONE 'Africa/Cairo')::date,
       GREATEST((now() AT TIME ZONE 'Africa/Cairo')::date, (k.""CreatedAtUtc"" AT TIME ZONE 'Africa/Cairo')::date),
       CASE WHEN k.""IsActive"" THEN 2 ELSE 3 END,
       CASE WHEN k.""IsActive"" THEN NULL ELSE now() END,
       NULL,
       CASE WHEN k.""IsActive"" THEN NULL ELSE 'migrated' END,
       true,
       now(),
       NULL
FROM (SELECT ""Id"", ""CreatedAtUtc"", ""IsActive"" FROM kit.""Kitchens"" ORDER BY ""CreatedAtUtc"", ""Id"") k;");

        // Every historic header joins its kitchen's generated season (the only season each kitchen has here).
        migrationBuilder.Sql(@"UPDATE kit.""ProductionPlans"" t SET ""SeasonId"" = s.""Id"" FROM kit.""Seasons"" s WHERE s.""KitchenId"" = t.""KitchenId"" AND t.""SeasonId"" IS NULL;");
        migrationBuilder.Sql(@"UPDATE kit.""ProductionOrders"" t SET ""SeasonId"" = s.""Id"" FROM kit.""Seasons"" s WHERE s.""KitchenId"" = t.""KitchenId"" AND t.""SeasonId"" IS NULL;");
        migrationBuilder.Sql(@"UPDATE kit.""MaterialRequests"" t SET ""SeasonId"" = s.""Id"" FROM kit.""Seasons"" s WHERE s.""KitchenId"" = t.""KitchenId"" AND t.""SeasonId"" IS NULL;");
        migrationBuilder.Sql(@"UPDATE kit.""KitchenDeliveries"" t SET ""SeasonId"" = s.""Id"" FROM kit.""Seasons"" s WHERE s.""KitchenId"" = t.""KitchenId"" AND t.""SeasonId"" IS NULL;");
        migrationBuilder.Sql(@"UPDATE kit.""MaterialWriteOffs"" t SET ""SeasonId"" = s.""Id"" FROM kit.""Seasons"" s WHERE s.""KitchenId"" = t.""KitchenId"" AND t.""SeasonId"" IS NULL;");
        migrationBuilder.Sql(@"UPDATE kit.""KitchenMaterialReturns"" t SET ""SeasonId"" = s.""Id"" FROM kit.""Seasons"" s WHERE s.""KitchenId"" = t.""KitchenId"" AND t.""SeasonId"" IS NULL;");
        migrationBuilder.Sql(@"UPDATE kit.""MealBatches"" t SET ""SeasonId"" = s.""Id"" FROM kit.""Seasons"" s WHERE s.""KitchenId"" = t.""KitchenId"" AND t.""SeasonId"" IS NULL;");
        migrationBuilder.Sql(@"UPDATE kit.""MealDistributions"" t SET ""SeasonId"" = s.""Id"" FROM kit.""Seasons"" s WHERE s.""KitchenId"" = t.""KitchenId"" AND t.""SeasonId"" IS NULL;");
        migrationBuilder.Sql(@"UPDATE kit.""MealWaste"" t SET ""SeasonId"" = s.""Id"" FROM kit.""Seasons"" s WHERE s.""KitchenId"" = t.""KitchenId"" AND t.""SeasonId"" IS NULL;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS kit.sea_number_seq;");

        migrationBuilder.DropForeignKey(
            name: "FK_KitchenDeliveries_Seasons_SeasonId",
            schema: "kit",
            table: "KitchenDeliveries");

        migrationBuilder.DropForeignKey(
            name: "FK_KitchenMaterialReturns_Seasons_SeasonId",
            schema: "kit",
            table: "KitchenMaterialReturns");

        migrationBuilder.DropForeignKey(
            name: "FK_MaterialRequests_Seasons_SeasonId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropForeignKey(
            name: "FK_MaterialWriteOffs_Seasons_SeasonId",
            schema: "kit",
            table: "MaterialWriteOffs");

        migrationBuilder.DropForeignKey(
            name: "FK_MealBatches_Seasons_SeasonId",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropForeignKey(
            name: "FK_MealDistributions_Seasons_SeasonId",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropForeignKey(
            name: "FK_MealWaste_Seasons_SeasonId",
            schema: "kit",
            table: "MealWaste");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductionOrders_Seasons_SeasonId",
            schema: "kit",
            table: "ProductionOrders");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductionPlans_Seasons_SeasonId",
            schema: "kit",
            table: "ProductionPlans");

        migrationBuilder.DropTable(
            name: "SeasonSponsors",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "Seasons",
            schema: "kit");

        migrationBuilder.DropIndex(
            name: "IX_ProductionPlans_SeasonId",
            schema: "kit",
            table: "ProductionPlans");

        migrationBuilder.DropIndex(
            name: "IX_ProductionOrders_SeasonId",
            schema: "kit",
            table: "ProductionOrders");

        migrationBuilder.DropIndex(
            name: "IX_MealWaste_SeasonId",
            schema: "kit",
            table: "MealWaste");

        migrationBuilder.DropIndex(
            name: "IX_MealDistributions_SeasonId",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropIndex(
            name: "IX_MealBatches_SeasonId",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropIndex(
            name: "IX_MaterialWriteOffs_SeasonId",
            schema: "kit",
            table: "MaterialWriteOffs");

        migrationBuilder.DropIndex(
            name: "IX_MaterialRequests_SeasonId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropIndex(
            name: "IX_KitchenMaterialReturns_SeasonId",
            schema: "kit",
            table: "KitchenMaterialReturns");

        migrationBuilder.DropIndex(
            name: "IX_KitchenDeliveries_SeasonId",
            schema: "kit",
            table: "KitchenDeliveries");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "ProductionPlans");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "ProductionOrders");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "MealWaste");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "MaterialWriteOffs");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "KitchenMaterialReturns");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "KitchenDeliveries");
    }
}
