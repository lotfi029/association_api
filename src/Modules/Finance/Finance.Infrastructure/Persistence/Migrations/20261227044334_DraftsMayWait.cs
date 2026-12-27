using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>
/// «حفظ كمسودة»: a Draft (or a Cancelled) income, expense or transfer may have no account, category or amount yet; every other status
/// needs all of them, as before. Only the two CHECKs change, and every stored row already fits the wider ones.
/// <para>
/// Down puts the old CHECKs back <c>NOT VALID</c>: an incomplete Draft saved meanwhile stays (BR-007), and from then on each new or
/// changed row must fit the old rule.
/// </para>
/// </summary>
public partial class _20261227044334_DraftsMayWait : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_Amount",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_Shape",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_Amount",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "\"Amount\" <= 100000000 AND (\"Amount\" > 0 OR (\"Amount\" = 0 AND \"Type\" IN (1, 2, 3) AND \"Status\" IN (1, 5)))");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_Shape",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "(\"Type\" IN (1, 2) AND \"FromAccountId\" IS NULL AND \"ToAccountId\" IS NULL AND ((\"AccountId\" IS NOT NULL AND \"CategoryId\" IS NOT NULL) OR \"Status\" IN (1, 5))) OR (\"Type\" = 3 AND ((\"FromAccountId\" IS NOT NULL AND \"ToAccountId\" IS NOT NULL AND \"ToFundId\" IS NOT NULL) OR \"Status\" IN (1, 5)) AND (\"FromAccountId\" IS NULL OR \"ToAccountId\" IS NULL OR \"FromAccountId\" <> \"ToAccountId\") AND (\"ToAccountId\" IS NULL) = (\"ToFundId\" IS NULL) AND \"AccountId\" IS NULL AND \"CategoryId\" IS NULL) OR (\"Type\" = 4 AND \"AccountId\" IS NOT NULL AND \"CategoryId\" IS NOT NULL AND \"AdjustmentSign\" IN (-1, 1)) OR (\"Type\" = 5 AND \"ReversesTransactionId\" IS NOT NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_Amount",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_Shape",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.Sql(
            "ALTER TABLE fin.\"FinancialTransactions\" ADD CONSTRAINT \"CK_FinancialTransactions_Amount\" CHECK (\"Amount\" <= 100000000 AND (\"Amount\" > 0 OR (\"Amount\" = 0 AND \"IsSystemGenerated\" AND \"Status\" IN (1, 5)))) NOT VALID;");

        migrationBuilder.Sql(
            "ALTER TABLE fin.\"FinancialTransactions\" ADD CONSTRAINT \"CK_FinancialTransactions_Shape\" CHECK ((\"Type\" IN (1, 2) AND \"FromAccountId\" IS NULL AND \"ToAccountId\" IS NULL AND ((\"AccountId\" IS NOT NULL AND \"CategoryId\" IS NOT NULL) OR (\"IsSystemGenerated\" AND \"Status\" IN (1, 5)))) OR (\"Type\" = 3 AND \"FromAccountId\" IS NOT NULL AND \"ToAccountId\" IS NOT NULL AND \"FromAccountId\" <> \"ToAccountId\" AND \"ToFundId\" IS NOT NULL AND \"AccountId\" IS NULL AND \"CategoryId\" IS NULL) OR (\"Type\" = 4 AND \"AccountId\" IS NOT NULL AND \"CategoryId\" IS NOT NULL AND \"AdjustmentSign\" IN (-1, 1)) OR (\"Type\" = 5 AND \"ReversesTransactionId\" IS NOT NULL)) NOT VALID;");
    }
}
