using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261221154914_NwfN3TransactionNeeds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "TransactionNeeds",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TransactionId = table.Column<Guid>(type: "uuid", nullable: false),
                NeedId = table.Column<Guid>(type: "uuid", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                CreatedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TransactionNeeds", x => x.Id);
                table.CheckConstraint("CK_TransactionNeeds_Amount", "\"Amount\" > 0");
                table.ForeignKey(
                    name: "FK_TransactionNeeds_FinancialTransactions_TransactionId",
                    column: x => x.TransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_TransactionNeeds_NeedId_TransactionId",
            schema: "fin",
            table: "TransactionNeeds",
            columns: new[] { "NeedId", "TransactionId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TransactionNeeds_TransactionId",
            schema: "fin",
            table: "TransactionNeeds",
            column: "TransactionId");

        // NWF N3 (03-schema): which needs an expense paid for is history - insert-only (row + TRUNCATE trigger, REVOKE).
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION fin.transaction_needs_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION '% is insert-only (NWF 03-schema)', TG_TABLE_NAME;
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_transaction_needs_immutable
            BEFORE UPDATE OR DELETE ON fin."TransactionNeeds"
            FOR EACH ROW EXECUTE FUNCTION fin.transaction_needs_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_transaction_needs_no_truncate
            BEFORE TRUNCATE ON fin."TransactionNeeds"
            FOR EACH STATEMENT EXECUTE FUNCTION fin.transaction_needs_immutable();
            """);
        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON fin.\"TransactionNeeds\" FROM PUBLIC;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "TransactionNeeds",
            schema: "fin");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS fin.transaction_needs_immutable();");
    }
}
