using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SpnRSponsorIssue : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_Doc_Issue",
            schema: "inv",
            table: "StockDocuments");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Doc_Issue",
            schema: "inv",
            table: "StockDocuments",
            sql: "\"DocType\" <> 3 OR \"IsReturn\" OR (\"IssueTo\" = 1 AND \"FamilyId\" IS NOT NULL) OR (\"IssueTo\" = 2 AND \"KitchenId\" IS NOT NULL) OR (\"IssueTo\" = 3 AND \"Reason\" IS NOT NULL) OR (\"IssueTo\" = 4 AND \"SupplierId\" IS NOT NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // SPN-R: an issue to a sponsor fails the old CHECK - restore the pre-SPN-R dump instead.
        migrationBuilder.Sql("""
            DO $spnr$
            BEGIN
                IF EXISTS (SELECT 1 FROM inv."StockDocuments" WHERE "IssueTo" = 4) THEN
                    RAISE EXCEPTION 'SpnRSponsorIssue Down refused: issues to a sponsor exist; restore the pre-SPN-R dump';
                END IF;
            END
            $spnr$;
            """);

        migrationBuilder.DropCheckConstraint(
            name: "CK_Doc_Issue",
            schema: "inv",
            table: "StockDocuments");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Doc_Issue",
            schema: "inv",
            table: "StockDocuments",
            sql: "\"DocType\" <> 3 OR \"IsReturn\" OR (\"IssueTo\" = 1 AND \"FamilyId\" IS NOT NULL) OR (\"IssueTo\" = 2 AND \"KitchenId\" IS NOT NULL) OR (\"IssueTo\" = 3 AND \"Reason\" IS NOT NULL)");
    }
}
