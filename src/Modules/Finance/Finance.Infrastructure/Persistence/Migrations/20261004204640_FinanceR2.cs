using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class FinanceR2 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "UX_Funds_SystemKind",
            schema: "fin",
            table: "Funds");

        migrationBuilder.AddColumn<byte>(
            name: "Kind",
            schema: "fin",
            table: "TransactionCategories",
            type: "smallint",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<Guid>(
            name: "LoanId",
            schema: "fin",
            table: "FinancialTransactions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "PayrollPostingId",
            schema: "fin",
            table: "FinancialTransactions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SettlesEntryId",
            schema: "fin",
            table: "FinancialTransactions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "AssetCategories",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                DefaultLifeYears = table.Column<int>(type: "integer", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AssetCategories", x => x.Id);
                table.CheckConstraint("CK_AssetCategories_Life", "\"DefaultLifeYears\" BETWEEN 0 AND 50");
            });

        migrationBuilder.CreateTable(
            name: "LoanCenters",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_LoanCenters", x => x.Id));

        migrationBuilder.CreateTable(
            name: "LoanProducts",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                DiscountRate = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: false),
                Months = table.Column<int>(type: "integer", nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                NetDue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Installment = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                LastInstallment = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                IsLocked = table.Column<bool>(type: "boolean", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LoanProducts", x => x.Id);
                table.CheckConstraint("CK_LoanProducts_Amount", "\"Amount\" > 0 AND \"Amount\" <= 100000000");
                table.CheckConstraint("CK_LoanProducts_DiscountRate", "\"DiscountRate\" BETWEEN 0 AND 1");
                table.CheckConstraint("CK_LoanProducts_Months", "\"Months\" BETWEEN 1 AND 120");
                table.CheckConstraint("CK_LoanProducts_Terms", "\"NetDue\" > 0 AND \"Installment\" > 0 AND \"LastInstallment\" > 0");
            });

        migrationBuilder.CreateTable(
            name: "LoanProjects",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_LoanProjects", x => x.Id));

        migrationBuilder.CreateTable(
            name: "PayrollPostings",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Year = table.Column<int>(type: "integer", nullable: false),
                Month = table.Column<int>(type: "integer", nullable: false),
                NoPayroll = table.Column<bool>(type: "boolean", nullable: false),
                Gross = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Insurance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Tax = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Other = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                EmployerShare = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Net = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                PostedBy = table.Column<Guid>(type: "uuid", nullable: true),
                PostedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ReversedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ReversedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ReverseReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PayrollPostings", x => x.Id);
                table.CheckConstraint("CK_PayrollPostings_Month", "\"Month\" BETWEEN 1 AND 12");
                table.CheckConstraint("CK_PayrollPostings_Status", "\"Status\" BETWEEN 1 AND 3");
            });

        migrationBuilder.CreateTable(
            name: "FixedAssets",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, collation: "ar_eg_icu"),
                CategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                Source = table.Column<byte>(type: "smallint", nullable: false),
                AcquiredOn = table.Column<DateOnly>(type: "date", nullable: false),
                Cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                OpeningDepreciation = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                LifeYears = table.Column<int>(type: "integer", nullable: false),
                PurchaseTransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                DonorSupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                Location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                CustodianEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                DisposedOn = table.Column<DateOnly>(type: "date", nullable: true),
                DisposalType = table.Column<byte>(type: "smallint", nullable: true),
                SaleTransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                DisposalReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FixedAssets", x => x.Id);
                table.CheckConstraint("CK_FixedAssets_Cost", "\"Cost\" > 0 AND \"Cost\" <= 100000000");
                table.CheckConstraint("CK_FixedAssets_DisposalType", "\"DisposalType\" IS NULL OR \"DisposalType\" BETWEEN 1 AND 4");
                table.CheckConstraint("CK_FixedAssets_Life", "\"LifeYears\" BETWEEN 0 AND 50");
                table.CheckConstraint("CK_FixedAssets_OpeningDepreciation", "\"OpeningDepreciation\" >= 0 AND \"OpeningDepreciation\" <= \"Cost\"");
                table.CheckConstraint("CK_FixedAssets_Source", "\"Source\" BETWEEN 1 AND 3");
                table.CheckConstraint("CK_FixedAssets_Status", "\"Status\" BETWEEN 1 AND 2");
                table.ForeignKey(
                    name: "FK_FixedAssets_AssetCategories_CategoryId",
                    column: x => x.CategoryId,
                    principalSchema: "fin",
                    principalTable: "AssetCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssets_FinancialTransactions_PurchaseTransactionId",
                    column: x => x.PurchaseTransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssets_FinancialTransactions_SaleTransactionId",
                    column: x => x.SaleTransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssets_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LoanVillages",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CenterId = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LoanVillages", x => x.Id);
                table.ForeignKey(
                    name: "FK_LoanVillages_LoanCenters_CenterId",
                    column: x => x.CenterId,
                    principalSchema: "fin",
                    principalTable: "LoanCenters",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PayrollPostingLines",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                PostingId = table.Column<Guid>(type: "uuid", nullable: false),
                DepartmentId = table.Column<Guid>(type: "uuid", nullable: false),
                DepartmentName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                Headcount = table.Column<int>(type: "integer", nullable: false),
                Gross = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Insurance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Tax = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Other = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                EmployerShare = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Net = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                TransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PayrollPostingLines", x => x.Id);
                table.CheckConstraint("CK_PayrollPostingLines_Amounts", "\"Gross\" >= 0 AND \"Insurance\" >= 0 AND \"Tax\" >= 0 AND \"Other\" >= 0 AND \"EmployerShare\" >= 0 AND \"Headcount\" >= 0");
                table.CheckConstraint("CK_PayrollPostingLines_Net", "\"Net\" = \"Gross\" - \"Insurance\" - \"Tax\" - \"Other\" AND \"Net\" >= 0");
                table.ForeignKey(
                    name: "FK_PayrollPostingLines_FinancialTransactions_TransactionId",
                    column: x => x.TransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PayrollPostingLines_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PayrollPostingLines_PayrollPostings_PostingId",
                    column: x => x.PostingId,
                    principalSchema: "fin",
                    principalTable: "PayrollPostings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "AssetDepreciation",
            schema: "fin",
            columns: table => new
            {
                AssetId = table.Column<Guid>(type: "uuid", nullable: false),
                Year = table.Column<int>(type: "integer", nullable: false),
                Month = table.Column<int>(type: "integer", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                AccumulatedAfter = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                RunId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AssetDepreciation", x => new { x.AssetId, x.Year, x.Month });
                table.CheckConstraint("CK_AssetDepreciation_Amount", "\"Amount\" > 0");
                table.CheckConstraint("CK_AssetDepreciation_Month", "\"Month\" BETWEEN 1 AND 12");
                table.ForeignKey(
                    name: "FK_AssetDepreciation_FixedAssets_AssetId",
                    column: x => x.AssetId,
                    principalSchema: "fin",
                    principalTable: "FixedAssets",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Borrowers",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FullName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                NationalId = table.Column<string>(type: "char(14)", nullable: false),
                Phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                CenterId = table.Column<Guid>(type: "uuid", nullable: false),
                VillageId = table.Column<Guid>(type: "uuid", nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Borrowers", x => x.Id);
                table.CheckConstraint("CK_Borrowers_NationalId", "\"NationalId\" ~ '^[0-9]{14}$'");
                table.ForeignKey(
                    name: "FK_Borrowers_LoanCenters_CenterId",
                    column: x => x.CenterId,
                    principalSchema: "fin",
                    principalTable: "LoanCenters",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Borrowers_LoanVillages_VillageId",
                    column: x => x.VillageId,
                    principalSchema: "fin",
                    principalTable: "LoanVillages",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Loans",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                BorrowerId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                RegistrationDate = table.Column<DateOnly>(type: "date", nullable: false),
                ExecutionDateOverride = table.Column<DateOnly>(type: "date", nullable: true),
                ExecutionDate = table.Column<DateOnly>(type: "date", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                DiscountRate = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: false),
                DiscountAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                NetDue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                InstallmentCount = table.Column<int>(type: "integer", nullable: false),
                InstallmentAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                LastInstallmentAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                CollectedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                WrittenOffAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                GuarantorName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                GuarantorNationalId = table.Column<string>(type: "char(14)", nullable: true),
                GuarantorPhone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                IsConcurrent = table.Column<bool>(type: "boolean", nullable: false),
                ConcurrentApprovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ConcurrentApprovedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                PayoutTransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Loans", x => x.Id);
                table.CheckConstraint("CK_Loans_Balance", "\"CollectedAmount\" + \"WrittenOffAmount\" <= \"NetDue\"");
                table.CheckConstraint("CK_Loans_Collected", "\"CollectedAmount\" BETWEEN 0 AND \"NetDue\"");
                table.CheckConstraint("CK_Loans_GuarantorNationalId", "\"GuarantorNationalId\" IS NULL OR \"GuarantorNationalId\" ~ '^[0-9]{14}$'");
                table.CheckConstraint("CK_Loans_InstallmentCount", "\"InstallmentCount\" BETWEEN 1 AND 120");
                table.CheckConstraint("CK_Loans_Status", "\"Status\" BETWEEN 1 AND 7");
                table.CheckConstraint("CK_Loans_Terms", "\"Amount\" > 0 AND \"NetDue\" > 0 AND \"DiscountRate\" BETWEEN 0 AND 1");
                table.CheckConstraint("CK_Loans_WrittenOff", "\"WrittenOffAmount\" >= 0");
                table.ForeignKey(
                    name: "FK_Loans_Borrowers_BorrowerId",
                    column: x => x.BorrowerId,
                    principalSchema: "fin",
                    principalTable: "Borrowers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Loans_FinancialTransactions_PayoutTransactionId",
                    column: x => x.PayoutTransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Loans_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Loans_LoanProducts_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "fin",
                    principalTable: "LoanProducts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Loans_LoanProjects_ProjectId",
                    column: x => x.ProjectId,
                    principalSchema: "fin",
                    principalTable: "LoanProjects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ContactLog",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                PartyType = table.Column<byte>(type: "smallint", nullable: false),
                PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: true),
                LoanId = table.Column<Guid>(type: "uuid", nullable: true),
                Reason = table.Column<byte>(type: "smallint", nullable: false),
                Outcome = table.Column<byte>(type: "smallint", nullable: false),
                FollowUpOn = table.Column<DateOnly>(type: "date", nullable: true),
                Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ContactedBy = table.Column<Guid>(type: "uuid", nullable: false),
                ContactedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ContactLog", x => x.Id);
                table.CheckConstraint("CK_ContactLog_Outcome", "\"Outcome\" BETWEEN 1 AND 7");
                table.CheckConstraint("CK_ContactLog_PartyType", "\"PartyType\" BETWEEN 1 AND 2");
                table.CheckConstraint("CK_ContactLog_Reason", "\"Reason\" BETWEEN 1 AND 4");
                table.ForeignKey(
                    name: "FK_ContactLog_Loans_LoanId",
                    column: x => x.LoanId,
                    principalSchema: "fin",
                    principalTable: "Loans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LoanInstallments",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                LoanId = table.Column<Guid>(type: "uuid", nullable: false),
                SeqNo = table.Column<int>(type: "integer", nullable: false),
                DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                PaidAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LoanInstallments", x => x.Id);
                table.CheckConstraint("CK_LoanInstallments_Amount", "\"Amount\" > 0");
                table.CheckConstraint("CK_LoanInstallments_Paid", "\"PaidAmount\" BETWEEN 0 AND \"Amount\"");
                table.ForeignKey(
                    name: "FK_LoanInstallments_Loans_LoanId",
                    column: x => x.LoanId,
                    principalSchema: "fin",
                    principalTable: "Loans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SimpleEntries",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Template = table.Column<byte>(type: "smallint", nullable: false),
                Date = table.Column<DateOnly>(type: "date", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                FromPlace = table.Column<byte>(type: "smallint", nullable: false),
                ToPlace = table.Column<byte>(type: "smallint", nullable: false),
                FromCategoryId = table.Column<Guid>(type: "uuid", nullable: true),
                ToCategoryId = table.Column<Guid>(type: "uuid", nullable: true),
                PartySupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                PartyText = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                RelatedTransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                SourceEntryId = table.Column<Guid>(type: "uuid", nullable: true),
                LoanId = table.Column<Guid>(type: "uuid", nullable: true),
                PayrollPostingId = table.Column<Guid>(type: "uuid", nullable: true),
                OpenAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                AttachmentPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                AttachmentFileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                AttachmentContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                ReversalOfId = table.Column<Guid>(type: "uuid", nullable: true),
                ReversedByEntryId = table.Column<Guid>(type: "uuid", nullable: true),
                IsSystemGenerated = table.Column<bool>(type: "boolean", nullable: false),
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
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SimpleEntries", x => x.Id);
                table.CheckConstraint("CK_SimpleEntries_Amount", "\"Amount\" > 0 AND \"Amount\" <= 100000000");
                table.CheckConstraint("CK_SimpleEntries_Category", "(\"FromPlace\" NOT IN (1, 2) OR \"FromCategoryId\" IS NOT NULL) AND (\"ToPlace\" NOT IN (1, 2) OR \"ToCategoryId\" IS NOT NULL)");
                table.CheckConstraint("CK_SimpleEntries_Open", "\"OpenAmount\" IS NULL OR \"OpenAmount\" BETWEEN 0 AND \"Amount\"");
                table.CheckConstraint("CK_SimpleEntries_Party", "(\"FromPlace\" NOT IN (3, 4) AND \"ToPlace\" NOT IN (3, 4)) OR \"PartySupplierId\" IS NOT NULL OR \"PartyText\" IS NOT NULL");
                table.CheckConstraint("CK_SimpleEntries_PlaceRange", "\"FromPlace\" BETWEEN 1 AND 7 AND \"ToPlace\" BETWEEN 1 AND 7");
                table.CheckConstraint("CK_SimpleEntries_Places", "\"FromPlace\" <> \"ToPlace\" OR \"FromCategoryId\" IS DISTINCT FROM \"ToCategoryId\"");
                table.CheckConstraint("CK_SimpleEntries_Status", "\"Status\" BETWEEN 1 AND 6");
                table.CheckConstraint("CK_SimpleEntries_Template", "\"Template\" BETWEEN 1 AND 7");
                table.ForeignKey(
                    name: "FK_SimpleEntries_FinancialTransactions_RelatedTransactionId",
                    column: x => x.RelatedTransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SimpleEntries_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SimpleEntries_Loans_LoanId",
                    column: x => x.LoanId,
                    principalSchema: "fin",
                    principalTable: "Loans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SimpleEntries_PayrollPostings_PayrollPostingId",
                    column: x => x.PayrollPostingId,
                    principalSchema: "fin",
                    principalTable: "PayrollPostings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SimpleEntries_SimpleEntries_ReversalOfId",
                    column: x => x.ReversalOfId,
                    principalSchema: "fin",
                    principalTable: "SimpleEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SimpleEntries_SimpleEntries_ReversedByEntryId",
                    column: x => x.ReversedByEntryId,
                    principalSchema: "fin",
                    principalTable: "SimpleEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SimpleEntries_SimpleEntries_SourceEntryId",
                    column: x => x.SourceEntryId,
                    principalSchema: "fin",
                    principalTable: "SimpleEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SimpleEntries_TransactionCategories_FromCategoryId",
                    column: x => x.FromCategoryId,
                    principalSchema: "fin",
                    principalTable: "TransactionCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SimpleEntries_TransactionCategories_ToCategoryId",
                    column: x => x.ToCategoryId,
                    principalSchema: "fin",
                    principalTable: "TransactionCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LoanAllocations",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TransactionId = table.Column<Guid>(type: "uuid", nullable: false),
                LoanId = table.Column<Guid>(type: "uuid", nullable: false),
                InstallmentId = table.Column<Guid>(type: "uuid", nullable: false),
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
                table.PrimaryKey("PK_LoanAllocations", x => x.Id);
                table.CheckConstraint("CK_LoanAllocations_Amount", "\"Amount\" > 0");
                table.ForeignKey(
                    name: "FK_LoanAllocations_FinancialTransactions_ReversedByTransaction~",
                    column: x => x.ReversedByTransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LoanAllocations_FinancialTransactions_TransactionId",
                    column: x => x.TransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LoanAllocations_LoanInstallments_InstallmentId",
                    column: x => x.InstallmentId,
                    principalSchema: "fin",
                    principalTable: "LoanInstallments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LoanAllocations_Loans_LoanId",
                    column: x => x.LoanId,
                    principalSchema: "fin",
                    principalTable: "Loans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_TransactionCategories_AppliesTo",
            schema: "fin",
            table: "TransactionCategories",
            sql: "\"AppliesTo\" BETWEEN 0 AND 3");

        migrationBuilder.AddCheckConstraint(
            name: "CK_TransactionCategories_Kind",
            schema: "fin",
            table: "TransactionCategories",
            sql: "\"Kind\" BETWEEN 0 AND 5");

        migrationBuilder.CreateIndex(
            name: "UX_Funds_SystemKind",
            schema: "fin",
            table: "Funds",
            column: "Kind",
            unique: true,
            filter: "\"Kind\" IN (1, 2, 4)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Funds_Kind",
            schema: "fin",
            table: "Funds",
            sql: "\"Kind\" BETWEEN 1 AND 4");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_LoanId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "LoanId");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_PayrollPostingId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "PayrollPostingId");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_SettlesEntryId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "SettlesEntryId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_OneLink",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "num_nonnulls(\"SponsorshipId\", \"LoanId\", \"SettlesEntryId\") <= 1");

        migrationBuilder.CreateIndex(
            name: "IX_AssetCategories_NameAr",
            schema: "fin",
            table: "AssetCategories",
            column: "NameAr",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_AssetDepreciation_RunId",
            schema: "fin",
            table: "AssetDepreciation",
            column: "RunId");

        migrationBuilder.CreateIndex(
            name: "IX_AssetDepreciation_Year_Month",
            schema: "fin",
            table: "AssetDepreciation",
            columns: new[] { "Year", "Month" });

        migrationBuilder.CreateIndex(
            name: "IX_Borrowers_BeneficiaryId",
            schema: "fin",
            table: "Borrowers",
            column: "BeneficiaryId");

        migrationBuilder.CreateIndex(
            name: "IX_Borrowers_CenterId",
            schema: "fin",
            table: "Borrowers",
            column: "CenterId");

        migrationBuilder.CreateIndex(
            name: "IX_Borrowers_NationalId",
            schema: "fin",
            table: "Borrowers",
            column: "NationalId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Borrowers_Phone",
            schema: "fin",
            table: "Borrowers",
            column: "Phone");

        migrationBuilder.CreateIndex(
            name: "IX_Borrowers_VillageId",
            schema: "fin",
            table: "Borrowers",
            column: "VillageId");

        migrationBuilder.CreateIndex(
            name: "IX_ContactLog_LoanId",
            schema: "fin",
            table: "ContactLog",
            column: "LoanId");

        migrationBuilder.CreateIndex(
            name: "IX_ContactLog_PartyType_PartyId_ContactedAtUtc",
            schema: "fin",
            table: "ContactLog",
            columns: new[] { "PartyType", "PartyId", "ContactedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssets_CategoryId",
            schema: "fin",
            table: "FixedAssets",
            column: "CategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssets_CustodianEmployeeId",
            schema: "fin",
            table: "FixedAssets",
            column: "CustodianEmployeeId");

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssets_FundId_Status",
            schema: "fin",
            table: "FixedAssets",
            columns: new[] { "FundId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssets_Number",
            schema: "fin",
            table: "FixedAssets",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssets_SaleTransactionId",
            schema: "fin",
            table: "FixedAssets",
            column: "SaleTransactionId");

        migrationBuilder.CreateIndex(
            name: "UX_FixedAssets_PurchaseTransactionId",
            schema: "fin",
            table: "FixedAssets",
            column: "PurchaseTransactionId",
            unique: true,
            filter: "\"PurchaseTransactionId\" IS NOT NULL AND \"IsActive\"");

        migrationBuilder.CreateIndex(
            name: "IX_LoanAllocations_InstallmentId",
            schema: "fin",
            table: "LoanAllocations",
            column: "InstallmentId");

        migrationBuilder.CreateIndex(
            name: "IX_LoanAllocations_LoanId",
            schema: "fin",
            table: "LoanAllocations",
            column: "LoanId");

        migrationBuilder.CreateIndex(
            name: "IX_LoanAllocations_ReversedByTransactionId",
            schema: "fin",
            table: "LoanAllocations",
            column: "ReversedByTransactionId");

        migrationBuilder.CreateIndex(
            name: "IX_LoanAllocations_TransactionId",
            schema: "fin",
            table: "LoanAllocations",
            column: "TransactionId");

        migrationBuilder.CreateIndex(
            name: "UX_LoanCenters_NameAr_Active",
            schema: "fin",
            table: "LoanCenters",
            column: "NameAr",
            unique: true,
            filter: "\"IsActive\"");

        migrationBuilder.CreateIndex(
            name: "IX_LoanInstallments_LoanId_SeqNo",
            schema: "fin",
            table: "LoanInstallments",
            columns: new[] { "LoanId", "SeqNo" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LoanProducts_NameAr",
            schema: "fin",
            table: "LoanProducts",
            column: "NameAr",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_LoanProjects_NameAr_Active",
            schema: "fin",
            table: "LoanProjects",
            column: "NameAr",
            unique: true,
            filter: "\"IsActive\"");

        migrationBuilder.CreateIndex(
            name: "IX_Loans_BorrowerId_Status",
            schema: "fin",
            table: "Loans",
            columns: new[] { "BorrowerId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_Loans_FundId",
            schema: "fin",
            table: "Loans",
            column: "FundId");

        migrationBuilder.CreateIndex(
            name: "IX_Loans_Number",
            schema: "fin",
            table: "Loans",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Loans_ProductId",
            schema: "fin",
            table: "Loans",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_Loans_ProjectId",
            schema: "fin",
            table: "Loans",
            column: "ProjectId");

        migrationBuilder.CreateIndex(
            name: "IX_Loans_Status",
            schema: "fin",
            table: "Loans",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "UX_Loans_PayoutTransactionId",
            schema: "fin",
            table: "Loans",
            column: "PayoutTransactionId",
            unique: true,
            filter: "\"PayoutTransactionId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_LoanVillages_CenterId_NameAr",
            schema: "fin",
            table: "LoanVillages",
            columns: new[] { "CenterId", "NameAr" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollPostingLines_FundId",
            schema: "fin",
            table: "PayrollPostingLines",
            column: "FundId");

        migrationBuilder.CreateIndex(
            name: "IX_PayrollPostingLines_PostingId_DepartmentId",
            schema: "fin",
            table: "PayrollPostingLines",
            columns: new[] { "PostingId", "DepartmentId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollPostingLines_TransactionId",
            schema: "fin",
            table: "PayrollPostingLines",
            column: "TransactionId");

        migrationBuilder.CreateIndex(
            name: "IX_PayrollPostings_Number",
            schema: "fin",
            table: "PayrollPostings",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_PayrollPostings_Month_Live",
            schema: "fin",
            table: "PayrollPostings",
            columns: new[] { "Year", "Month" },
            unique: true,
            filter: "\"Status\" <> 3");

        migrationBuilder.CreateIndex(
            name: "IX_SimpleEntries_FromCategoryId",
            schema: "fin",
            table: "SimpleEntries",
            column: "FromCategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_SimpleEntries_FundId_Status_Date",
            schema: "fin",
            table: "SimpleEntries",
            columns: new[] { "FundId", "Status", "Date" });

        migrationBuilder.CreateIndex(
            name: "IX_SimpleEntries_LoanId",
            schema: "fin",
            table: "SimpleEntries",
            column: "LoanId");

        migrationBuilder.CreateIndex(
            name: "IX_SimpleEntries_Number",
            schema: "fin",
            table: "SimpleEntries",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SimpleEntries_PartySupplierId",
            schema: "fin",
            table: "SimpleEntries",
            column: "PartySupplierId");

        migrationBuilder.CreateIndex(
            name: "IX_SimpleEntries_PayrollPostingId",
            schema: "fin",
            table: "SimpleEntries",
            column: "PayrollPostingId");

        migrationBuilder.CreateIndex(
            name: "IX_SimpleEntries_RelatedTransactionId",
            schema: "fin",
            table: "SimpleEntries",
            column: "RelatedTransactionId");

        migrationBuilder.CreateIndex(
            name: "IX_SimpleEntries_ReversedByEntryId",
            schema: "fin",
            table: "SimpleEntries",
            column: "ReversedByEntryId");

        migrationBuilder.CreateIndex(
            name: "IX_SimpleEntries_SourceEntryId",
            schema: "fin",
            table: "SimpleEntries",
            column: "SourceEntryId");

        migrationBuilder.CreateIndex(
            name: "IX_SimpleEntries_ToCategoryId",
            schema: "fin",
            table: "SimpleEntries",
            column: "ToCategoryId");

        migrationBuilder.CreateIndex(
            name: "UX_SimpleEntries_ReversalOfId",
            schema: "fin",
            table: "SimpleEntries",
            column: "ReversalOfId",
            unique: true,
            filter: "\"ReversalOfId\" IS NOT NULL AND \"Status\" NOT IN (4, 5)");

        migrationBuilder.AddForeignKey(
            name: "FK_FinancialTransactions_Loans_LoanId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "LoanId",
            principalSchema: "fin",
            principalTable: "Loans",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_FinancialTransactions_PayrollPostings_PayrollPostingId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "PayrollPostingId",
            principalSchema: "fin",
            principalTable: "PayrollPostings",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_FinancialTransactions_SimpleEntries_SettlesEntryId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "SettlesEntryId",
            principalSchema: "fin",
            principalTable: "SimpleEntries",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        // Rev. 2 (D-3): the contact log is insert-only - the TransactionStatusHistory shape (InitialFin): one function, a
        // row trigger for UPDATE/DELETE and a statement trigger for TRUNCATE. REVOKE is kept for a real least-privilege
        // role; the local superuser bypasses it, so the triggers are what enforce it.
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION fin.contact_log_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION 'fin.ContactLog is insert-only; UPDATE, DELETE and TRUNCATE are not permitted.';
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_contact_log_immutable
            BEFORE UPDATE OR DELETE ON fin."ContactLog"
            FOR EACH ROW EXECUTE FUNCTION fin.contact_log_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_contact_log_no_truncate
            BEFORE TRUNCATE ON fin."ContactLog"
            FOR EACH STATEMENT EXECUTE FUNCTION fin.contact_log_immutable();
            """);
        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON fin.\"ContactLog\" FROM PUBLIC;");

        // Rev. 2 document numbers: LN_ (loans), STL_ (simple entries - ADJ_ is taken, K-6), FA_ (assets), PRL_ (payroll).
        // Not gapless: a rolled-back transaction burns its number, like every other fin sequence.
        foreach (string sequence in new[] { "ln", "stl", "fa", "prl" })
        {
            migrationBuilder.Sql($"CREATE SEQUENCE fin.{sequence}_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
            migrationBuilder.Sql($"COMMENT ON SEQUENCE fin.{sequence}_number_seq IS 'Document numbers - not gapless (a rolled-back transaction burns its number).';");
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (string sequence in new[] { "ln", "stl", "fa", "prl" })
        {
            migrationBuilder.Sql($"DROP SEQUENCE IF EXISTS fin.{sequence}_number_seq;");
        }

        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_contact_log_no_truncate ON fin.\"ContactLog\";");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_contact_log_immutable ON fin.\"ContactLog\";");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS fin.contact_log_immutable();");

        migrationBuilder.DropForeignKey(
            name: "FK_FinancialTransactions_Loans_LoanId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropForeignKey(
            name: "FK_FinancialTransactions_PayrollPostings_PayrollPostingId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropForeignKey(
            name: "FK_FinancialTransactions_SimpleEntries_SettlesEntryId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropTable(
            name: "AssetDepreciation",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ContactLog",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "LoanAllocations",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "PayrollPostingLines",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "SimpleEntries",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "FixedAssets",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "LoanInstallments",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "PayrollPostings",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "AssetCategories",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "Loans",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "Borrowers",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "LoanProducts",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "LoanProjects",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "LoanVillages",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "LoanCenters",
            schema: "fin");

        migrationBuilder.DropCheckConstraint(
            name: "CK_TransactionCategories_AppliesTo",
            schema: "fin",
            table: "TransactionCategories");

        migrationBuilder.DropCheckConstraint(
            name: "CK_TransactionCategories_Kind",
            schema: "fin",
            table: "TransactionCategories");

        migrationBuilder.DropIndex(
            name: "UX_Funds_SystemKind",
            schema: "fin",
            table: "Funds");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Funds_Kind",
            schema: "fin",
            table: "Funds");

        migrationBuilder.DropIndex(
            name: "IX_FinancialTransactions_LoanId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropIndex(
            name: "IX_FinancialTransactions_PayrollPostingId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropIndex(
            name: "IX_FinancialTransactions_SettlesEntryId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_OneLink",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "Kind",
            schema: "fin",
            table: "TransactionCategories");

        migrationBuilder.DropColumn(
            name: "LoanId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "PayrollPostingId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "SettlesEntryId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.CreateIndex(
            name: "UX_Funds_SystemKind",
            schema: "fin",
            table: "Funds",
            column: "Kind",
            unique: true,
            filter: "\"Kind\" IN (1, 2)");
    }
}
