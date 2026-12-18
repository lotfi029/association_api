using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261218084214_PartyAccountsV1 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "PartyMoveId",
            schema: "fin",
            table: "FinancialTransactions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "PartyAccounts",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                PartyType = table.Column<byte>(type: "smallint", nullable: false),
                PartyId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                FreeFundId = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PartyAccounts", x => x.Id);
                table.CheckConstraint("CK_PartyAccounts_Party", "(\"PartyType\" = 3) = (\"PartyId\" IS NULL)");
                table.CheckConstraint("CK_PartyAccounts_Status", "\"Status\" IN (1, 2)");
                table.CheckConstraint("CK_PartyAccounts_Type", "\"PartyType\" BETWEEN 1 AND 3");
                table.ForeignKey(
                    name: "FK_PartyAccounts_Funds_FreeFundId",
                    column: x => x.FreeFundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "TransactionPartyLines",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TransactionId = table.Column<Guid>(type: "uuid", nullable: false),
                PartyType = table.Column<byte>(type: "smallint", nullable: false),
                PartyId = table.Column<Guid>(type: "uuid", nullable: true),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: true),
                Direction = table.Column<byte>(type: "smallint", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                ForPartyType = table.Column<byte>(type: "smallint", nullable: true),
                ForPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                OrderId = table.Column<Guid>(type: "uuid", nullable: true),
                OrderLineId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TransactionPartyLines", x => x.Id);
                table.CheckConstraint("CK_TransactionPartyLines_Amount", "\"Amount\" > 0");
                table.CheckConstraint("CK_TransactionPartyLines_Kind", "\"Kind\" BETWEEN 1 AND 10");
                table.CheckConstraint("CK_TransactionPartyLines_Party", "(\"PartyType\" = 3) = (\"PartyId\" IS NULL)");
                table.ForeignKey(
                    name: "FK_TransactionPartyLines_FinancialTransactions_TransactionId",
                    column: x => x.TransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TransactionPartyLines_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PartyLedger",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                PartyAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: true),
                Direction = table.Column<byte>(type: "smallint", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Date = table.Column<DateOnly>(type: "date", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                TransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                OrderId = table.Column<Guid>(type: "uuid", nullable: true),
                ForPartyAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                MoveId = table.Column<Guid>(type: "uuid", nullable: true),
                PostedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                PostedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PartyLedger", x => x.Id);
                table.CheckConstraint("CK_PartyLedger_Amount", "\"Amount\" > 0");
                table.CheckConstraint("CK_PartyLedger_Direction", "\"Direction\" IN (1, 2)");
                table.CheckConstraint("CK_PartyLedger_Kind", "\"Kind\" BETWEEN 1 AND 10");
                table.ForeignKey(
                    name: "FK_PartyLedger_FinancialTransactions_TransactionId",
                    column: x => x.TransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PartyLedger_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PartyLedger_PartyAccounts_ForPartyAccountId",
                    column: x => x.ForPartyAccountId,
                    principalSchema: "fin",
                    principalTable: "PartyAccounts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PartyLedger_PartyAccounts_PartyAccountId",
                    column: x => x.PartyAccountId,
                    principalSchema: "fin",
                    principalTable: "PartyAccounts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PartyPocketLimits",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                PartyAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: false),
                SpendLimit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PartyPocketLimits", x => x.Id);
                table.CheckConstraint("CK_PartyPocketLimits_Limit", "\"SpendLimit\" > 0 AND \"SpendLimit\" <= 10000000");
                table.ForeignKey(
                    name: "FK_PartyPocketLimits_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PartyPocketLimits_PartyAccounts_PartyAccountId",
                    column: x => x.PartyAccountId,
                    principalSchema: "fin",
                    principalTable: "PartyAccounts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PartyAccounts_FreeFundId",
            schema: "fin",
            table: "PartyAccounts",
            column: "FreeFundId");

        migrationBuilder.CreateIndex(
            name: "IX_PartyAccounts_Number",
            schema: "fin",
            table: "PartyAccounts",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_PartyAccounts_Party",
            schema: "fin",
            table: "PartyAccounts",
            columns: new[] { "PartyType", "PartyId" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_PartyLedger_ForPartyAccountId",
            schema: "fin",
            table: "PartyLedger",
            column: "ForPartyAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_PartyLedger_FundId",
            schema: "fin",
            table: "PartyLedger",
            column: "FundId");

        migrationBuilder.CreateIndex(
            name: "IX_PartyLedger_MoveId",
            schema: "fin",
            table: "PartyLedger",
            column: "MoveId");

        migrationBuilder.CreateIndex(
            name: "IX_PartyLedger_PartyAccountId_FundId_SponsorshipId",
            schema: "fin",
            table: "PartyLedger",
            columns: new[] { "PartyAccountId", "FundId", "SponsorshipId" });

        migrationBuilder.CreateIndex(
            name: "IX_PartyLedger_TransactionId",
            schema: "fin",
            table: "PartyLedger",
            column: "TransactionId");

        migrationBuilder.CreateIndex(
            name: "IX_PartyPocketLimits_FundId",
            schema: "fin",
            table: "PartyPocketLimits",
            column: "FundId");

        migrationBuilder.CreateIndex(
            name: "IX_PartyPocketLimits_PartyAccountId_FundId_SponsorshipId",
            schema: "fin",
            table: "PartyPocketLimits",
            columns: new[] { "PartyAccountId", "FundId", "SponsorshipId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TransactionPartyLines_FundId",
            schema: "fin",
            table: "TransactionPartyLines",
            column: "FundId");

        migrationBuilder.CreateIndex(
            name: "IX_TransactionPartyLines_TransactionId",
            schema: "fin",
            table: "TransactionPartyLines",
            column: "TransactionId");

        // PTY: the party ledger is insert-only, the MoneyLedger shape (row trigger + no-truncate trigger + REVOKE).
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION fin.party_ledger_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION 'fin.PartyLedger is insert-only; UPDATE, DELETE and TRUNCATE are not permitted.';
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_party_ledger_immutable
            BEFORE UPDATE OR DELETE ON fin."PartyLedger"
            FOR EACH ROW EXECUTE FUNCTION fin.party_ledger_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_party_ledger_no_truncate
            BEFORE TRUNCATE ON fin."PartyLedger"
            FOR EACH STATEMENT EXECUTE FUNCTION fin.party_ledger_immutable();
            """);
        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON fin.\"PartyLedger\" FROM PUBLIC;");
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS fin.pty_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("COMMENT ON SEQUENCE fin.pty_number_seq IS 'Party account numbers PTY_ - not gapless.';");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_party_ledger_no_truncate ON fin.\"PartyLedger\";");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_party_ledger_immutable ON fin.\"PartyLedger\";");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS fin.pty_number_seq;");

        migrationBuilder.DropTable(
            name: "PartyLedger",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "PartyPocketLimits",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "TransactionPartyLines",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "PartyAccounts",
            schema: "fin");

        migrationBuilder.DropColumn(
            name: "PartyMoveId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.Sql("DROP FUNCTION IF EXISTS fin.party_ledger_immutable();");
    }
}
