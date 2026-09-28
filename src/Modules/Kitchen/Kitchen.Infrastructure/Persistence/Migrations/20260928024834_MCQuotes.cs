using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class MCQuotes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // MC-A2 (M5): DQ_000001 numbering, like every other kit document sequence.
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS kit.dq_number_seq START WITH 1 INCREMENT BY 1;");

        migrationBuilder.CreateTable(
            name: "DonationQuotes",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SeasonId = table.Column<Guid>(type: "uuid", nullable: true),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: true),
                DonorSupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                DonorNameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true, collation: "ar_eg_icu"),
                DonorPhone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                MealId = table.Column<Guid>(type: "uuid", nullable: false),
                Servings = table.Column<int>(type: "integer", nullable: false),
                Mode = table.Column<byte>(type: "smallint", nullable: false),
                ValidUntil = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                AgreedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                ProductionOrderId = table.Column<Guid>(type: "uuid", nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                PerMealTotal = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                Total = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                MoneyTotal = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                InKindTotal = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                UnpricedCount = table.Column<int>(type: "integer", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DonationQuotes", x => x.Id);
                table.CheckConstraint("CK_DonationQuotes_Servings", "\"Servings\" > 0");
                table.ForeignKey(
                    name: "FK_DonationQuotes_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DonationQuotes_Meals_MealId",
                    column: x => x.MealId,
                    principalSchema: "kit",
                    principalTable: "Meals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DonationQuotes_ProductionOrders_ProductionOrderId",
                    column: x => x.ProductionOrderId,
                    principalSchema: "kit",
                    principalTable: "ProductionOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DonationQuotes_Seasons_SeasonId",
                    column: x => x.SeasonId,
                    principalSchema: "kit",
                    principalTable: "Seasons",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DonationQuoteLines",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                QuoteId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: true),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                UnitAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                QtyPerMeal = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                UnitPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                ValuePerMeal = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                Value = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                PriceSource = table.Column<byte>(type: "smallint", nullable: false),
                DonorProvides = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DonationQuoteLines", x => x.Id);
                table.ForeignKey(
                    name: "FK_DonationQuoteLines_DonationQuotes_QuoteId",
                    column: x => x.QuoteId,
                    principalSchema: "kit",
                    principalTable: "DonationQuotes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DonationQuoteLines_QuoteId",
            schema: "kit",
            table: "DonationQuoteLines",
            column: "QuoteId");

        migrationBuilder.CreateIndex(
            name: "IX_DonationQuotes_DonorSupplierId",
            schema: "kit",
            table: "DonationQuotes",
            column: "DonorSupplierId");

        migrationBuilder.CreateIndex(
            name: "IX_DonationQuotes_KitchenId",
            schema: "kit",
            table: "DonationQuotes",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_DonationQuotes_MealId",
            schema: "kit",
            table: "DonationQuotes",
            column: "MealId");

        migrationBuilder.CreateIndex(
            name: "IX_DonationQuotes_Number",
            schema: "kit",
            table: "DonationQuotes",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DonationQuotes_ProductionOrderId",
            schema: "kit",
            table: "DonationQuotes",
            column: "ProductionOrderId");

        migrationBuilder.CreateIndex(
            name: "IX_DonationQuotes_SeasonId_Status",
            schema: "kit",
            table: "DonationQuotes",
            columns: new[] { "SeasonId", "Status" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS kit.dq_number_seq;");

        migrationBuilder.DropTable(
            name: "DonationQuoteLines",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "DonationQuotes",
            schema: "kit");
    }
}
