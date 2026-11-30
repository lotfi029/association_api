using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SEProgramOrders : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS fin.pgo_number_seq;");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ProgramEvents_Kind",
            schema: "fin",
            table: "ProgramEvents");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_OneLink",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.AddColumn<Guid>(
            name: "ProgramId",
            schema: "fin",
            table: "FinancialTransactions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ProgramOrderLineId",
            schema: "fin",
            table: "FinancialTransactions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "ProgramOrders",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                IsEmergency = table.Column<bool>(type: "boolean", nullable: false),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                PreparedBy = table.Column<Guid>(type: "uuid", nullable: false),
                PreparedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ApprovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ApprovedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                AccountId = table.Column<Guid>(type: "uuid", nullable: true),
                CancelledBy = table.Column<Guid>(type: "uuid", nullable: true),
                CancelledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProgramOrders", x => x.Id);
                table.CheckConstraint("CK_ProgramOrders_Emergency", "NOT \"IsEmergency\" OR \"Reason\" IS NOT NULL");
                table.CheckConstraint("CK_ProgramOrders_Kind", "\"Kind\" BETWEEN 1 AND 2");
                table.CheckConstraint("CK_ProgramOrders_Maker", "\"ApprovedBy\" IS NULL OR \"ApprovedBy\" <> \"PreparedBy\"");
                table.CheckConstraint("CK_ProgramOrders_Status", "\"Status\" BETWEEN 1 AND 4");
                table.ForeignKey(
                    name: "FK_ProgramOrders_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProgramOrders_Programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "fin",
                    principalTable: "Programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProgramOrderLines",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                EnrollmentId = table.Column<Guid>(type: "uuid", nullable: false),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                SupportEntryId = table.Column<Guid>(type: "uuid", nullable: true),
                DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                NeedLineId = table.Column<Guid>(type: "uuid", nullable: true),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                ProgramItemId = table.Column<Guid>(type: "uuid", nullable: true),
                ItemId = table.Column<Guid>(type: "uuid", nullable: true),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: true),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                UnitValue = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                Value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Funding = table.Column<byte>(type: "smallint", nullable: false),
                PoolPart = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                DebtAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                TransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                IssueGroupId = table.Column<Guid>(type: "uuid", nullable: true),
                Delivery = table.Column<byte>(type: "smallint", nullable: false),
                DeliveryNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                DeliveredBy = table.Column<Guid>(type: "uuid", nullable: true),
                DeliveredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ProofPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ProofFileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                ProofContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProgramOrderLines", x => x.Id);
                table.CheckConstraint("CK_ProgramOrderLines_Delivery", "\"Delivery\" BETWEEN 1 AND 3 AND (\"Delivery\" <> 2 OR \"ProofPath\" IS NOT NULL) AND (\"Delivery\" <> 3 OR \"DeliveryNote\" IS NOT NULL)");
                table.CheckConstraint("CK_ProgramOrderLines_Kind", "(\"Kind\" = 1 AND \"Amount\" > 0 AND \"ProgramItemId\" IS NULL AND \"Funding\" BETWEEN 1 AND 3) OR (\"Kind\" = 2 AND \"Amount\" IS NULL AND \"ProgramItemId\" IS NOT NULL AND \"Quantity\" > 0 AND \"Funding\" = 4)");
                table.CheckConstraint("CK_ProgramOrderLines_Money", "\"Value\" >= 0 AND \"PoolPart\" >= 0 AND \"DebtAmount\" >= 0");
                table.CheckConstraint("CK_ProgramOrderLines_Occurrence", "(\"SupportEntryId\" IS NULL) = (\"DueDate\" IS NULL)");
                table.ForeignKey(
                    name: "FK_ProgramOrderLines_ProgramEnrollments_EnrollmentId",
                    column: x => x.EnrollmentId,
                    principalSchema: "fin",
                    principalTable: "ProgramEnrollments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProgramOrderLines_ProgramItems_ProgramItemId",
                    column: x => x.ProgramItemId,
                    principalSchema: "fin",
                    principalTable: "ProgramItems",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProgramOrderLines_ProgramOrders_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "fin",
                    principalTable: "ProgramOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProgramOrderLines_Programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "fin",
                    principalTable: "Programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProgramOrderLines_SupportEntries_SupportEntryId",
                    column: x => x.SupportEntryId,
                    principalSchema: "fin",
                    principalTable: "SupportEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProgramOrderCharges",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                LineId = table.Column<Guid>(type: "uuid", nullable: false),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                ProgramSponsorId = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorSupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                DebtAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProgramOrderCharges", x => x.Id);
                table.CheckConstraint("CK_ProgramOrderCharges_Amount", "\"Amount\" > 0 AND \"DebtAmount\" >= 0 AND \"DebtAmount\" <= \"Amount\"");
                table.ForeignKey(
                    name: "FK_ProgramOrderCharges_ProgramOrderLines_LineId",
                    column: x => x.LineId,
                    principalSchema: "fin",
                    principalTable: "ProgramOrderLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProgramOrderCharges_ProgramSponsors_ProgramSponsorId",
                    column: x => x.ProgramSponsorId,
                    principalSchema: "fin",
                    principalTable: "ProgramSponsors",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProgramOrderCharges_Programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "fin",
                    principalTable: "Programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProgramEvents_Kind",
            schema: "fin",
            table: "ProgramEvents",
            sql: "\"Kind\" BETWEEN 1 AND 30");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_ProgramId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "ProgramId",
            filter: "\"ProgramId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_ProgramOrderLineId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "ProgramOrderLineId",
            filter: "\"ProgramOrderLineId\" IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_OneLink",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "num_nonnulls(\"SponsorshipId\", \"LoanId\", \"SettlesEntryId\", \"ProgramId\") <= 1");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_ProgramLine",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "\"ProgramOrderLineId\" IS NULL OR (\"ProgramId\" IS NOT NULL AND \"Type\" = 2)");

        migrationBuilder.CreateIndex(
            name: "IX_ProgramOrderCharges_LineId",
            schema: "fin",
            table: "ProgramOrderCharges",
            column: "LineId");

        migrationBuilder.CreateIndex(
            name: "IX_ProgramOrderCharges_ProgramId_SponsorSupplierId",
            schema: "fin",
            table: "ProgramOrderCharges",
            columns: new[] { "ProgramId", "SponsorSupplierId" });

        migrationBuilder.CreateIndex(
            name: "IX_ProgramOrderCharges_ProgramSponsorId",
            schema: "fin",
            table: "ProgramOrderCharges",
            column: "ProgramSponsorId");

        migrationBuilder.CreateIndex(
            name: "IX_ProgramOrderLines_EnrollmentId",
            schema: "fin",
            table: "ProgramOrderLines",
            column: "EnrollmentId");

        migrationBuilder.CreateIndex(
            name: "IX_ProgramOrderLines_FamilyId",
            schema: "fin",
            table: "ProgramOrderLines",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "IX_ProgramOrderLines_IssueGroupId",
            schema: "fin",
            table: "ProgramOrderLines",
            column: "IssueGroupId",
            filter: "\"IssueGroupId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ProgramOrderLines_OrderId",
            schema: "fin",
            table: "ProgramOrderLines",
            column: "OrderId");

        migrationBuilder.CreateIndex(
            name: "IX_ProgramOrderLines_ProgramId_IsActive",
            schema: "fin",
            table: "ProgramOrderLines",
            columns: new[] { "ProgramId", "IsActive" });

        migrationBuilder.CreateIndex(
            name: "IX_ProgramOrderLines_ProgramItemId",
            schema: "fin",
            table: "ProgramOrderLines",
            column: "ProgramItemId");

        migrationBuilder.CreateIndex(
            name: "UX_ProgramOrderLines_Occurrence",
            schema: "fin",
            table: "ProgramOrderLines",
            columns: new[] { "SupportEntryId", "DueDate" },
            unique: true,
            filter: "\"IsActive\" AND \"SupportEntryId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ProgramOrders_FundId",
            schema: "fin",
            table: "ProgramOrders",
            column: "FundId");

        migrationBuilder.CreateIndex(
            name: "IX_ProgramOrders_Number",
            schema: "fin",
            table: "ProgramOrders",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProgramOrders_ProgramId_Status",
            schema: "fin",
            table: "ProgramOrders",
            columns: new[] { "ProgramId", "Status" });

        migrationBuilder.AddForeignKey(
            name: "FK_FinancialTransactions_ProgramOrderLines_ProgramOrderLineId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "ProgramOrderLineId",
            principalSchema: "fin",
            principalTable: "ProgramOrderLines",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_FinancialTransactions_Programs_ProgramId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "ProgramId",
            principalSchema: "fin",
            principalTable: "Programs",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS fin.pgo_number_seq;");

        migrationBuilder.DropForeignKey(
            name: "FK_FinancialTransactions_ProgramOrderLines_ProgramOrderLineId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropForeignKey(
            name: "FK_FinancialTransactions_Programs_ProgramId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropTable(
            name: "ProgramOrderCharges",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ProgramOrderLines",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ProgramOrders",
            schema: "fin");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ProgramEvents_Kind",
            schema: "fin",
            table: "ProgramEvents");

        migrationBuilder.DropIndex(
            name: "IX_FinancialTransactions_ProgramId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropIndex(
            name: "IX_FinancialTransactions_ProgramOrderLineId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_OneLink",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_ProgramLine",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "ProgramId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "ProgramOrderLineId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProgramEvents_Kind",
            schema: "fin",
            table: "ProgramEvents",
            sql: "\"Kind\" BETWEEN 1 AND 23");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_OneLink",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "num_nonnulls(\"SponsorshipId\", \"LoanId\", \"SettlesEntryId\") <= 1");
    }
}
