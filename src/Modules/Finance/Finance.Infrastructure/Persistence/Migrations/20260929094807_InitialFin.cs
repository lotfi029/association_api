using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialFin : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "fin");

        // The M10/C9 precedent (InitialKit): idempotent, a no-op when hr/inv/kit already created it on this database.
        migrationBuilder.Sql(
            "CREATE COLLATION IF NOT EXISTS public.ar_eg_icu (provider = icu, locale = 'ar-EG', deterministic = true);");

        migrationBuilder.CreateTable(
            name: "Funds",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                IsSystem = table.Column<bool>(type: "boolean", nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_Funds", x => x.Id));

        migrationBuilder.CreateTable(
            name: "Settings",
            schema: "fin",
            columns: table => new
            {
                Key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Value = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                Category = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_Settings", x => x.Key));

        migrationBuilder.CreateTable(
            name: "SponsorSettings",
            schema: "fin",
            columns: table => new
            {
                SupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                GraceDays = table.Column<int>(type: "integer", nullable: false),
                OverpaymentPolicy = table.Column<byte>(type: "smallint", nullable: false),
                ModifiedBy = table.Column<Guid>(type: "uuid", nullable: false),
                ModifiedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SponsorSettings", x => x.SupplierId);
                table.CheckConstraint("CK_SponsorSettings_GraceDays", "\"GraceDays\" BETWEEN 0 AND 365");
            });

        migrationBuilder.CreateTable(
            name: "TransactionCategories",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                Direction = table.Column<byte>(type: "smallint", nullable: false),
                AppliesTo = table.Column<byte>(type: "smallint", nullable: false),
                ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                IsSystem = table.Column<bool>(type: "boolean", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TransactionCategories", x => x.Id);
                table.ForeignKey(
                    name: "FK_TransactionCategories_TransactionCategories_ParentId",
                    column: x => x.ParentId,
                    principalSchema: "fin",
                    principalTable: "TransactionCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FinancialAccounts",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                Type = table.Column<byte>(type: "smallint", nullable: false),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                BankName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                BankBranch = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                AccountNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Iban = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: true),
                CustodianEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                OpeningBalance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                OpeningDate = table.Column<DateOnly>(type: "date", nullable: false),
                Balance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FinancialAccounts", x => x.Id);
                table.CheckConstraint("CK_FinancialAccounts_Balance", "\"Balance\" >= 0");
                table.CheckConstraint("CK_FinancialAccounts_BankFields", "\"Type\" <> 2 OR (\"BankName\" IS NOT NULL AND \"AccountNumber\" IS NOT NULL)");
                table.CheckConstraint("CK_FinancialAccounts_OpeningBalance", "\"OpeningBalance\" >= 0");
                table.ForeignKey(
                    name: "FK_FinancialAccounts_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FundAccess",
            schema: "fin",
            columns: table => new
            {
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                GrantedBy = table.Column<Guid>(type: "uuid", nullable: false),
                GrantedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FundAccess", x => new { x.FundId, x.EmployeeId });
                table.ForeignKey(
                    name: "FK_FundAccess_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Sponsorships",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SponsorSupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: false),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                CategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                IntervalUnit = table.Column<byte>(type: "smallint", nullable: false),
                IntervalCount = table.Column<int>(type: "integer", nullable: false),
                Preset = table.Column<byte>(type: "smallint", nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                Purpose = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                ActivatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ActivatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                SuspendedFrom = table.Column<DateOnly>(type: "date", nullable: true),
                SuspendedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CancelledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CompleteReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Sponsorships", x => x.Id);
                table.CheckConstraint("CK_Sponsorships_Amount", "\"Amount\" > 0");
                table.CheckConstraint("CK_Sponsorships_Dates", "\"EndDate\" >= \"StartDate\"");
                table.CheckConstraint("CK_Sponsorships_IntervalCount", "\"IntervalCount\" BETWEEN 1 AND 366");
                table.ForeignKey(
                    name: "FK_Sponsorships_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Sponsorships_TransactionCategories_CategoryId",
                    column: x => x.CategoryId,
                    principalSchema: "fin",
                    principalTable: "TransactionCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SponsorshipInstallments",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: false),
                SeqNo = table.Column<int>(type: "integer", nullable: false),
                PeriodStart = table.Column<DateOnly>(type: "date", nullable: false),
                PeriodEnd = table.Column<DateOnly>(type: "date", nullable: false),
                DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                ExpectedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                PaidAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                State = table.Column<byte>(type: "smallint", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SponsorshipInstallments", x => x.Id);
                table.CheckConstraint("CK_SponsorshipInstallments_Expected", "\"ExpectedAmount\" > 0");
                table.CheckConstraint("CK_SponsorshipInstallments_Paid", "\"PaidAmount\" >= 0 AND \"PaidAmount\" <= \"ExpectedAmount\"");
                table.ForeignKey(
                    name: "FK_SponsorshipInstallments_Sponsorships_SponsorshipId",
                    column: x => x.SponsorshipId,
                    principalSchema: "fin",
                    principalTable: "Sponsorships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "CashCountLines",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReconciliationId = table.Column<Guid>(type: "uuid", nullable: false),
                Denomination = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                Count = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CashCountLines", x => x.Id);
                table.CheckConstraint("CK_CashCountLines_Count", "\"Count\" >= 0");
                table.CheckConstraint("CK_CashCountLines_Denomination", "\"Denomination\" > 0");
            });

        migrationBuilder.CreateTable(
            name: "FinancialTransactions",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Type = table.Column<byte>(type: "smallint", nullable: false),
                Date = table.Column<DateOnly>(type: "date", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                AccountId = table.Column<Guid>(type: "uuid", nullable: true),
                FromAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                ToAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                FundKind = table.Column<byte>(type: "smallint", nullable: false),
                ToFundId = table.Column<Guid>(type: "uuid", nullable: true),
                IsInterFund = table.Column<bool>(type: "boolean", nullable: false),
                CategoryId = table.Column<Guid>(type: "uuid", nullable: true),
                AdjustmentSign = table.Column<short>(type: "smallint", nullable: true),
                PaymentMethod = table.Column<byte>(type: "smallint", nullable: true),
                SourceSupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                SourceText = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                PayeeSupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                PayeeBeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                PayeeText = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: true),
                SeasonId = table.Column<Guid>(type: "uuid", nullable: true),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: true),
                SourceReceiptId = table.Column<Guid>(type: "uuid", nullable: true),
                SourcePurchaseOrderId = table.Column<Guid>(type: "uuid", nullable: true),
                ProductionOrderId = table.Column<Guid>(type: "uuid", nullable: true),
                ReconciliationId = table.Column<Guid>(type: "uuid", nullable: true),
                ReversesTransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                ReversedByTransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                IsSystemGenerated = table.Column<bool>(type: "boolean", nullable: false),
                NeedsReview = table.Column<bool>(type: "boolean", nullable: false),
                NeedsReviewReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                AttachmentPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                AttachmentFileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                AttachmentContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                SubmittedBy = table.Column<Guid>(type: "uuid", nullable: true),
                SubmittedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ApprovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ApprovedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                RejectedBy = table.Column<Guid>(type: "uuid", nullable: true),
                RejectedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                RejectReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CancelledBy = table.Column<Guid>(type: "uuid", nullable: true),
                CancelledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ReversalReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FinancialTransactions", x => x.Id);
                table.CheckConstraint("CK_FinancialTransactions_Amount", "\"Amount\" <= 100000000 AND (\"Amount\" > 0 OR (\"Amount\" = 0 AND \"IsSystemGenerated\" AND \"Status\" IN (1, 5)))");
                table.CheckConstraint("CK_FinancialTransactions_Kitchen", "(\"KitchenId\" IS NULL AND \"SeasonId\" IS NULL) OR \"FundKind\" = 2");
                table.CheckConstraint("CK_FinancialTransactions_Shape", "(\"Type\" IN (1, 2) AND \"FromAccountId\" IS NULL AND \"ToAccountId\" IS NULL AND ((\"AccountId\" IS NOT NULL AND \"CategoryId\" IS NOT NULL) OR (\"IsSystemGenerated\" AND \"Status\" IN (1, 5)))) OR (\"Type\" = 3 AND \"FromAccountId\" IS NOT NULL AND \"ToAccountId\" IS NOT NULL AND \"FromAccountId\" <> \"ToAccountId\" AND \"ToFundId\" IS NOT NULL AND \"AccountId\" IS NULL AND \"CategoryId\" IS NULL) OR (\"Type\" = 4 AND \"AccountId\" IS NOT NULL AND \"CategoryId\" IS NOT NULL AND \"AdjustmentSign\" IN (-1, 1)) OR (\"Type\" = 5 AND \"ReversesTransactionId\" IS NOT NULL)");
                table.CheckConstraint("CK_FinancialTransactions_ToFund", "\"Type\" IN (3, 5) OR (\"ToFundId\" IS NULL AND NOT \"IsInterFund\")");
                table.ForeignKey(
                    name: "FK_FinancialTransactions_FinancialAccounts_AccountId",
                    column: x => x.AccountId,
                    principalSchema: "fin",
                    principalTable: "FinancialAccounts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FinancialTransactions_FinancialAccounts_FromAccountId",
                    column: x => x.FromAccountId,
                    principalSchema: "fin",
                    principalTable: "FinancialAccounts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FinancialTransactions_FinancialAccounts_ToAccountId",
                    column: x => x.ToAccountId,
                    principalSchema: "fin",
                    principalTable: "FinancialAccounts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FinancialTransactions_FinancialTransactions_ReversedByTrans~",
                    column: x => x.ReversedByTransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FinancialTransactions_FinancialTransactions_ReversesTransac~",
                    column: x => x.ReversesTransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FinancialTransactions_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FinancialTransactions_Funds_ToFundId",
                    column: x => x.ToFundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FinancialTransactions_Sponsorships_SponsorshipId",
                    column: x => x.SponsorshipId,
                    principalSchema: "fin",
                    principalTable: "Sponsorships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FinancialTransactions_TransactionCategories_CategoryId",
                    column: x => x.CategoryId,
                    principalSchema: "fin",
                    principalTable: "TransactionCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MoneyLedger",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                TransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                EntryType = table.Column<byte>(type: "smallint", nullable: false),
                Date = table.Column<DateOnly>(type: "date", nullable: false),
                CategoryId = table.Column<Guid>(type: "uuid", nullable: true),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: true),
                PostedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PostedBy = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MoneyLedger", x => x.Id);
                table.CheckConstraint("CK_MoneyLedger_Amount", "\"Amount\" <> 0");
                table.CheckConstraint("CK_MoneyLedger_Document", "\"TransactionId\" IS NOT NULL OR \"EntryType\" = 1");
                table.ForeignKey(
                    name: "FK_MoneyLedger_FinancialAccounts_AccountId",
                    column: x => x.AccountId,
                    principalSchema: "fin",
                    principalTable: "FinancialAccounts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_MoneyLedger_FinancialTransactions_TransactionId",
                    column: x => x.TransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_MoneyLedger_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_MoneyLedger_TransactionCategories_CategoryId",
                    column: x => x.CategoryId,
                    principalSchema: "fin",
                    principalTable: "TransactionCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Reconciliations",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                AsOfDate = table.Column<DateOnly>(type: "date", nullable: false),
                SystemBalance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                CountedBalance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                StatementBalance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                OutstandingIn = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                OutstandingOut = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Difference = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                AdjustmentTransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                PreparedBy = table.Column<Guid>(type: "uuid", nullable: false),
                SubmittedBy = table.Column<Guid>(type: "uuid", nullable: true),
                SubmittedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ApprovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ApprovedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CancelledBy = table.Column<Guid>(type: "uuid", nullable: true),
                CancelledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Reconciliations", x => x.Id);
                table.ForeignKey(
                    name: "FK_Reconciliations_FinancialAccounts_AccountId",
                    column: x => x.AccountId,
                    principalSchema: "fin",
                    principalTable: "FinancialAccounts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Reconciliations_FinancialTransactions_AdjustmentTransaction~",
                    column: x => x.AdjustmentTransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Reconciliations_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SponsorshipAllocations",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TransactionId = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: false),
                InstallmentId = table.Column<Guid>(type: "uuid", nullable: true),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                AllocatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                IsReversed = table.Column<bool>(type: "boolean", nullable: false),
                ReversedByTransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                ReversedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SponsorshipAllocations", x => x.Id);
                table.CheckConstraint("CK_SponsorshipAllocations_Amount", "\"Amount\" > 0");
                table.ForeignKey(
                    name: "FK_SponsorshipAllocations_FinancialTransactions_ReversedByTran~",
                    column: x => x.ReversedByTransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SponsorshipAllocations_FinancialTransactions_TransactionId",
                    column: x => x.TransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SponsorshipAllocations_SponsorshipInstallments_InstallmentId",
                    column: x => x.InstallmentId,
                    principalSchema: "fin",
                    principalTable: "SponsorshipInstallments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SponsorshipAllocations_Sponsorships_SponsorshipId",
                    column: x => x.SponsorshipId,
                    principalSchema: "fin",
                    principalTable: "Sponsorships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "TransactionStatusHistory",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TransactionId = table.Column<Guid>(type: "uuid", nullable: false),
                FromStatus = table.Column<byte>(type: "smallint", nullable: true),
                ToStatus = table.Column<byte>(type: "smallint", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TransactionStatusHistory", x => x.Id);
                table.ForeignKey(
                    name: "FK_TransactionStatusHistory_FinancialTransactions_TransactionId",
                    column: x => x.TransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ReconciliationItems",
            schema: "fin",
            columns: table => new
            {
                LedgerEntryId = table.Column<Guid>(type: "uuid", nullable: false),
                ReconciliationId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReconciliationItems", x => x.LedgerEntryId);
                table.ForeignKey(
                    name: "FK_ReconciliationItems_MoneyLedger_LedgerEntryId",
                    column: x => x.LedgerEntryId,
                    principalSchema: "fin",
                    principalTable: "MoneyLedger",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ReconciliationItems_Reconciliations_ReconciliationId",
                    column: x => x.ReconciliationId,
                    principalSchema: "fin",
                    principalTable: "Reconciliations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_CashCountLines_ReconciliationId_Denomination",
            schema: "fin",
            table: "CashCountLines",
            columns: new[] { "ReconciliationId", "Denomination" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FinancialAccounts_FundId",
            schema: "fin",
            table: "FinancialAccounts",
            column: "FundId");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialAccounts_Number",
            schema: "fin",
            table: "FinancialAccounts",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_AccountId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "AccountId");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_CategoryId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "CategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_FromAccountId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "FromAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_FundId_Date",
            schema: "fin",
            table: "FinancialTransactions",
            columns: new[] { "FundId", "Date" });

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_KitchenId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_Number",
            schema: "fin",
            table: "FinancialTransactions",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_ReconciliationId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "ReconciliationId");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_ReversedByTransactionId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "ReversedByTransactionId");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_SourcePurchaseOrderId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "SourcePurchaseOrderId");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_SponsorshipId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "SponsorshipId");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_Status_Type",
            schema: "fin",
            table: "FinancialTransactions",
            columns: new[] { "Status", "Type" });

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_ToAccountId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "ToAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_ToFundId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "ToFundId");

        migrationBuilder.CreateIndex(
            name: "UX_FinancialTransactions_ReversesTransactionId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "ReversesTransactionId",
            unique: true,
            filter: "\"ReversesTransactionId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "UX_FinancialTransactions_SourceReceiptId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "SourceReceiptId",
            unique: true,
            filter: "\"SourceReceiptId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_FundAccess_EmployeeId",
            schema: "fin",
            table: "FundAccess",
            column: "EmployeeId");

        migrationBuilder.CreateIndex(
            name: "IX_Funds_Code",
            schema: "fin",
            table: "Funds",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_Funds_SystemKind",
            schema: "fin",
            table: "Funds",
            column: "Kind",
            unique: true,
            filter: "\"Kind\" IN (1, 2)");

        migrationBuilder.CreateIndex(
            name: "IX_MoneyLedger_AccountId_Date",
            schema: "fin",
            table: "MoneyLedger",
            columns: new[] { "AccountId", "Date" });

        migrationBuilder.CreateIndex(
            name: "IX_MoneyLedger_CategoryId",
            schema: "fin",
            table: "MoneyLedger",
            column: "CategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_MoneyLedger_FundId_Date",
            schema: "fin",
            table: "MoneyLedger",
            columns: new[] { "FundId", "Date" });

        migrationBuilder.CreateIndex(
            name: "IX_MoneyLedger_TransactionId",
            schema: "fin",
            table: "MoneyLedger",
            column: "TransactionId");

        migrationBuilder.CreateIndex(
            name: "IX_ReconciliationItems_ReconciliationId",
            schema: "fin",
            table: "ReconciliationItems",
            column: "ReconciliationId");

        migrationBuilder.CreateIndex(
            name: "IX_Reconciliations_AccountId_Status_AsOfDate",
            schema: "fin",
            table: "Reconciliations",
            columns: new[] { "AccountId", "Status", "AsOfDate" });

        migrationBuilder.CreateIndex(
            name: "IX_Reconciliations_AdjustmentTransactionId",
            schema: "fin",
            table: "Reconciliations",
            column: "AdjustmentTransactionId");

        migrationBuilder.CreateIndex(
            name: "IX_Reconciliations_FundId",
            schema: "fin",
            table: "Reconciliations",
            column: "FundId");

        migrationBuilder.CreateIndex(
            name: "IX_Reconciliations_Number",
            schema: "fin",
            table: "Reconciliations",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_Reconciliations_Open",
            schema: "fin",
            table: "Reconciliations",
            column: "AccountId",
            unique: true,
            filter: "\"Status\" IN (1, 2)");

        migrationBuilder.CreateIndex(
            name: "IX_SponsorshipAllocations_InstallmentId",
            schema: "fin",
            table: "SponsorshipAllocations",
            column: "InstallmentId");

        migrationBuilder.CreateIndex(
            name: "IX_SponsorshipAllocations_ReversedByTransactionId",
            schema: "fin",
            table: "SponsorshipAllocations",
            column: "ReversedByTransactionId");

        migrationBuilder.CreateIndex(
            name: "IX_SponsorshipAllocations_SponsorshipId",
            schema: "fin",
            table: "SponsorshipAllocations",
            column: "SponsorshipId");

        migrationBuilder.CreateIndex(
            name: "IX_SponsorshipAllocations_TransactionId",
            schema: "fin",
            table: "SponsorshipAllocations",
            column: "TransactionId");

        migrationBuilder.CreateIndex(
            name: "IX_SponsorshipInstallments_SponsorshipId_DueDate",
            schema: "fin",
            table: "SponsorshipInstallments",
            columns: new[] { "SponsorshipId", "DueDate" });

        migrationBuilder.CreateIndex(
            name: "IX_SponsorshipInstallments_SponsorshipId_SeqNo",
            schema: "fin",
            table: "SponsorshipInstallments",
            columns: new[] { "SponsorshipId", "SeqNo" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Sponsorships_BeneficiaryId",
            schema: "fin",
            table: "Sponsorships",
            column: "BeneficiaryId");

        migrationBuilder.CreateIndex(
            name: "IX_Sponsorships_CategoryId",
            schema: "fin",
            table: "Sponsorships",
            column: "CategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_Sponsorships_FundId",
            schema: "fin",
            table: "Sponsorships",
            column: "FundId");

        migrationBuilder.CreateIndex(
            name: "IX_Sponsorships_Number",
            schema: "fin",
            table: "Sponsorships",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Sponsorships_SponsorSupplierId",
            schema: "fin",
            table: "Sponsorships",
            column: "SponsorSupplierId");

        migrationBuilder.CreateIndex(
            name: "IX_Sponsorships_Status",
            schema: "fin",
            table: "Sponsorships",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_TransactionCategories_Code",
            schema: "fin",
            table: "TransactionCategories",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TransactionCategories_Direction_NameAr",
            schema: "fin",
            table: "TransactionCategories",
            columns: new[] { "Direction", "NameAr" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TransactionCategories_ParentId",
            schema: "fin",
            table: "TransactionCategories",
            column: "ParentId");

        migrationBuilder.CreateIndex(
            name: "IX_TransactionStatusHistory_TransactionId_AtUtc",
            schema: "fin",
            table: "TransactionStatusHistory",
            columns: new[] { "TransactionId", "AtUtc" });

        migrationBuilder.AddForeignKey(
            name: "FK_CashCountLines_Reconciliations_ReconciliationId",
            schema: "fin",
            table: "CashCountLines",
            column: "ReconciliationId",
            principalSchema: "fin",
            principalTable: "Reconciliations",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_FinancialTransactions_Reconciliations_ReconciliationId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "ReconciliationId",
            principalSchema: "fin",
            principalTable: "Reconciliations",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        // The money ledger and the status trail are insert-only - the InitialKit shape (lines 1076-1097): one function,
        // a row trigger for UPDATE/DELETE and a statement trigger for TRUNCATE (a row trigger never fires for TRUNCATE).
        // REVOKE is kept for a real least-privilege role; the local superuser bypasses it, so the triggers enforce it.
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION fin.money_ledger_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION 'fin.MoneyLedger is insert-only; UPDATE, DELETE and TRUNCATE are not permitted.';
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_money_ledger_immutable
            BEFORE UPDATE OR DELETE ON fin."MoneyLedger"
            FOR EACH ROW EXECUTE FUNCTION fin.money_ledger_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_money_ledger_no_truncate
            BEFORE TRUNCATE ON fin."MoneyLedger"
            FOR EACH STATEMENT EXECUTE FUNCTION fin.money_ledger_immutable();
            """);
        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON fin.\"MoneyLedger\" FROM PUBLIC;");

        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION fin.transaction_status_history_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION 'fin.TransactionStatusHistory is insert-only; UPDATE, DELETE and TRUNCATE are not permitted.';
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_transaction_status_history_immutable
            BEFORE UPDATE OR DELETE ON fin."TransactionStatusHistory"
            FOR EACH ROW EXECUTE FUNCTION fin.transaction_status_history_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_transaction_status_history_no_truncate
            BEFORE TRUNCATE ON fin."TransactionStatusHistory"
            FOR EACH STATEMENT EXECUTE FUNCTION fin.transaction_status_history_immutable();
            """);
        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON fin.\"TransactionStatusHistory\" FROM PUBLIC;");

        // Document numbers (FAC_, INC_, EXP_, TRF_, ADJ_, REV_, SPN_, REC_). Not gapless - the Inventory/Kitchen
        // DocumentNumbering reasoning: a sequence never serialises two concurrent creations behind one another.
        foreach (string sequence in new[] { "fac", "inc", "exp", "trf", "adj", "rev", "spn", "rec" })
        {
            migrationBuilder.Sql($"CREATE SEQUENCE fin.{sequence}_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (string sequence in new[] { "fac", "inc", "exp", "trf", "adj", "rev", "spn", "rec" })
        {
            migrationBuilder.Sql($"DROP SEQUENCE IF EXISTS fin.{sequence}_number_seq;");
        }

        // Dropping the tables drops their triggers; the functions go explicitly.
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_money_ledger_no_truncate ON fin.\"MoneyLedger\";");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_money_ledger_immutable ON fin.\"MoneyLedger\";");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_transaction_status_history_no_truncate ON fin.\"TransactionStatusHistory\";");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_transaction_status_history_immutable ON fin.\"TransactionStatusHistory\";");

        migrationBuilder.DropForeignKey(
            name: "FK_FinancialTransactions_Reconciliations_ReconciliationId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropTable(
            name: "CashCountLines",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "FundAccess",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ReconciliationItems",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "Settings",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "SponsorSettings",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "SponsorshipAllocations",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "TransactionStatusHistory",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "MoneyLedger",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "SponsorshipInstallments",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "Reconciliations",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "FinancialTransactions",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "FinancialAccounts",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "Sponsorships",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "Funds",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "TransactionCategories",
            schema: "fin");

        migrationBuilder.Sql("DROP FUNCTION IF EXISTS fin.money_ledger_immutable();");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS fin.transaction_status_history_immutable();");
    }
}
