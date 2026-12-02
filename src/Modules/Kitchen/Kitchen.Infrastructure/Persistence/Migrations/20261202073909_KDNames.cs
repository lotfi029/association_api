using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KDNames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "NameAr",
            schema: "kit",
            table: "ProductionRequests",
            type: "character varying(120)",
            maxLength: 120,
            nullable: false,
            defaultValue: "",
            collation: "ar_eg_icu");

        migrationBuilder.AddColumn<string>(
            name: "NameAr",
            schema: "kit",
            table: "ProductionLines",
            type: "character varying(120)",
            maxLength: 120,
            nullable: true,
            collation: "ar_eg_icu");

        // Existing requests are named after their kitchen and period, the rule a new request without a name follows
        // (RequestNames.DefaultAsync); the empty default exists only to add the column.
        migrationBuilder.Sql("""
            UPDATE kit."ProductionRequests" r
            SET "NameAr" = left(coalesce(k."NameAr", 'طلب إنتاج') || ' — ' ||
                CASE WHEN r."PeriodTo" IS NOT NULL AND r."PeriodTo" <> coalesce(r."PeriodFrom", r."RequestedOn")
                     THEN to_char(coalesce(r."PeriodFrom", r."RequestedOn"), 'DD/MM') || ' إلى ' || to_char(r."PeriodTo", 'DD/MM')
                     ELSE to_char(coalesce(r."PeriodFrom", r."RequestedOn"), 'DD/MM/YYYY') END, 120)
            FROM kit."Kitchens" k
            WHERE k."Id" = r."KitchenId" AND r."NameAr" = '';
            """);
        migrationBuilder.Sql("""ALTER TABLE kit."ProductionRequests" ALTER COLUMN "NameAr" DROP DEFAULT;""");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "NameAr",
            schema: "kit",
            table: "ProductionRequests");

        migrationBuilder.DropColumn(
            name: "NameAr",
            schema: "kit",
            table: "ProductionLines");
    }
}
