using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SpnEngine : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "spn");

        migrationBuilder.CreateTable(
            name: "DurationTypes",
            schema: "spn",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                Unit = table.Column<byte>(type: "smallint", nullable: false),
                Every = table.Column<int>(type: "integer", nullable: false),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DurationTypes", x => x.Id);
                table.CheckConstraint("CK_DurationTypes_Range", "\"Unit\" BETWEEN 1 AND 4 AND \"Every\" BETWEEN 1 AND 366");
            });

        migrationBuilder.CreateTable(
            name: "Events",
            schema: "spn",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Subject = table.Column<byte>(type: "smallint", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: true),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: true),
                Kind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                NoteAr = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Events", x => x.Id);
                table.CheckConstraint("CK_Events_Subject", "\"Subject\" BETWEEN 1 AND 5");
            });

        migrationBuilder.CreateTable(
            name: "Settings",
            schema: "spn",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MonthSwitchDay = table.Column<int>(type: "integer", nullable: false),
                GraceDays = table.Column<int>(type: "integer", nullable: false),
                ApprovalLimit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_Settings", x => x.Id));

        migrationBuilder.CreateTable(
            name: "Sponsorships",
            schema: "spn",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Type = table.Column<byte>(type: "smallint", nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, collation: "ar_eg_icu"),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                TargetFamilies = table.Column<int>(type: "integer", nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                CloseReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ClosedOn = table.Column<DateOnly>(type: "date", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Sponsorships", x => x.Id);
                table.CheckConstraint("CK_Sponsorships_Enums", "\"Type\" IN (1, 2) AND \"Status\" BETWEEN 1 AND 4");
            });

        migrationBuilder.CreateTable(
            name: "Needs",
            schema: "spn",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                NeedLineId = table.Column<Guid>(type: "uuid", nullable: true),
                TitleAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, collation: "ar_eg_icu"),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                Nature = table.Column<byte>(type: "smallint", nullable: false),
                DurationTypeId = table.Column<Guid>(type: "uuid", nullable: true),
                DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                ItemId = table.Column<Guid>(type: "uuid", nullable: true),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: true),
                PriceSource = table.Column<byte>(type: "smallint", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                SubmittedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ApprovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ApprovedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                EndReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                EndedOn = table.Column<DateOnly>(type: "date", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Needs1", x => x.Id);
                table.CheckConstraint("CK_Needs_Enums", "\"Kind\" IN (1, 2) AND \"Nature\" IN (1, 2) AND \"PriceSource\" IN (1, 2) AND \"Status\" BETWEEN 1 AND 6");
                table.CheckConstraint("CK_Needs_Goods", "\"Nature\" = 1 OR (\"ItemId\" IS NOT NULL AND \"WarehouseId\" IS NOT NULL)");
                table.CheckConstraint("CK_Needs_Repeating", "\"Kind\" = 1 OR \"DurationTypeId\" IS NOT NULL");
                table.ForeignKey(
                    name: "FK_Needs_DurationTypes_DurationTypeId",
                    column: x => x.DurationTypeId,
                    principalSchema: "spn",
                    principalTable: "DurationTypes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Orders",
            schema: "spn",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: false),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                Total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                PreparedBy = table.Column<Guid>(type: "uuid", nullable: false),
                ApprovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ApprovedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ExecutedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ExecutedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                FundBalanceAtExecution = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Orders", x => x.Id);
                table.CheckConstraint("CK_Orders_Enums", "\"Kind\" IN (1, 2) AND \"Status\" BETWEEN 1 AND 5 AND \"Total\" >= 0");
                table.ForeignKey(
                    name: "FK_Orders_Sponsorships_SponsorshipId",
                    column: x => x.SponsorshipId,
                    principalSchema: "spn",
                    principalTable: "Sponsorships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SponsorshipMembers",
            schema: "spn",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: false),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                Share = table.Column<byte>(type: "smallint", nullable: false),
                PaysIn = table.Column<byte>(type: "smallint", nullable: false),
                DurationTypeId = table.Column<Guid>(type: "uuid", nullable: true),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                EndReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SponsorshipMembers", x => x.Id);
                table.CheckConstraint("CK_SponsorshipMembers_Enums", "\"Share\" IN (1, 2, 3) AND \"PaysIn\" IN (1, 2) AND \"Status\" IN (1, 2)");
                table.ForeignKey(
                    name: "FK_SponsorshipMembers_DurationTypes_DurationTypeId",
                    column: x => x.DurationTypeId,
                    principalSchema: "spn",
                    principalTable: "DurationTypes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SponsorshipMembers_Sponsorships_SponsorshipId",
                    column: x => x.SponsorshipId,
                    principalSchema: "spn",
                    principalTable: "Sponsorships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "NeedCosts",
            schema: "spn",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NeedId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                UnitPrice = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                PriceSource = table.Column<byte>(type: "smallint", nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ProposedBy = table.Column<Guid>(type: "uuid", nullable: false),
                ProposedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                DecidedBy = table.Column<Guid>(type: "uuid", nullable: true),
                DecidedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DecisionNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NeedCosts", x => x.Id);
                table.CheckConstraint("CK_NeedCosts_Amount", "\"Amount\" > 0 AND \"Kind\" IN (1, 2) AND \"Status\" IN (1, 2, 3)");
                table.ForeignKey(
                    name: "FK_NeedCosts_Needs_NeedId",
                    column: x => x.NeedId,
                    principalSchema: "spn",
                    principalTable: "Needs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Assignments",
            schema: "spn",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NeedId = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: false),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                MemberId = table.Column<Guid>(type: "uuid", nullable: true),
                FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                ToDate = table.Column<DateOnly>(type: "date", nullable: true),
                Source = table.Column<byte>(type: "smallint", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                EndReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                AssignedBy = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Assignments", x => x.Id);
                table.CheckConstraint("CK_Assignments_Enums", "\"Source\" IN (1, 2) AND \"Status\" IN (1, 2)");
                table.ForeignKey(
                    name: "FK_Assignments_Needs_NeedId",
                    column: x => x.NeedId,
                    principalSchema: "spn",
                    principalTable: "Needs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Assignments_SponsorshipMembers_MemberId",
                    column: x => x.MemberId,
                    principalSchema: "spn",
                    principalTable: "SponsorshipMembers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Assignments_Sponsorships_SponsorshipId",
                    column: x => x.SponsorshipId,
                    principalSchema: "spn",
                    principalTable: "Sponsorships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MemberAmounts",
            schema: "spn",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MemberId = table.Column<Guid>(type: "uuid", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MemberAmounts", x => x.Id);
                table.CheckConstraint("CK_MemberAmounts_Amount", "\"Amount\" > 0");
                table.ForeignKey(
                    name: "FK_MemberAmounts_SponsorshipMembers_MemberId",
                    column: x => x.MemberId,
                    principalSchema: "spn",
                    principalTable: "SponsorshipMembers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Payments",
            schema: "spn",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: false),
                MemberId = table.Column<Guid>(type: "uuid", nullable: false),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                PaidOn = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                Reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                RecordedBy = table.Column<Guid>(type: "uuid", nullable: false),
                DecidedBy = table.Column<Guid>(type: "uuid", nullable: true),
                DecidedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DecisionNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Payments", x => x.Id);
                table.CheckConstraint("CK_Payments_Amount", "\"Amount\" > 0 AND \"Status\" BETWEEN 1 AND 4");
                table.ForeignKey(
                    name: "FK_Payments_SponsorshipMembers_MemberId",
                    column: x => x.MemberId,
                    principalSchema: "spn",
                    principalTable: "SponsorshipMembers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Payments_Sponsorships_SponsorshipId",
                    column: x => x.SponsorshipId,
                    principalSchema: "spn",
                    principalTable: "Sponsorships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "OrderLines",
            schema: "spn",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                AssignmentId = table.Column<Guid>(type: "uuid", nullable: false),
                NeedId = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: false),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                ItemId = table.Column<Guid>(type: "uuid", nullable: true),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: true),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                FundedBy = table.Column<byte>(type: "smallint", nullable: false),
                MemberId = table.Column<Guid>(type: "uuid", nullable: true),
                IsLiveLine = table.Column<bool>(type: "boolean", nullable: false),
                Delivery = table.Column<byte>(type: "smallint", nullable: false),
                ProofFileId = table.Column<Guid>(type: "uuid", nullable: true),
                ProofFileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                DeliveryNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ConfirmedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ConfirmedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrderLines", x => x.Id);
                table.CheckConstraint("CK_OrderLines_Enums", "\"FundedBy\" IN (1, 2, 3) AND \"Delivery\" IN (1, 2, 3) AND \"Amount\" >= 0");
                table.ForeignKey(
                    name: "FK_OrderLines_Assignments_AssignmentId",
                    column: x => x.AssignmentId,
                    principalSchema: "spn",
                    principalTable: "Assignments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_OrderLines_Orders_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "spn",
                    principalTable: "Orders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Assignments_FamilyId",
            schema: "spn",
            table: "Assignments",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "IX_Assignments_MemberId",
            schema: "spn",
            table: "Assignments",
            column: "MemberId");

        migrationBuilder.CreateIndex(
            name: "IX_Assignments_SponsorshipId",
            schema: "spn",
            table: "Assignments",
            column: "SponsorshipId");

        migrationBuilder.CreateIndex(
            name: "UX_Assignments_Need_Live",
            schema: "spn",
            table: "Assignments",
            column: "NeedId",
            unique: true,
            filter: "\"Status\" = 1");

        migrationBuilder.CreateIndex(
            name: "UX_DurationTypes_NameAr",
            schema: "spn",
            table: "DurationTypes",
            column: "NameAr",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Events_FamilyId",
            schema: "spn",
            table: "Events",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "IX_Events_SponsorshipId",
            schema: "spn",
            table: "Events",
            column: "SponsorshipId");

        migrationBuilder.CreateIndex(
            name: "IX_Events_Subject",
            schema: "spn",
            table: "Events",
            columns: new[] { "Subject", "SubjectId" });

        migrationBuilder.CreateIndex(
            name: "UX_MemberAmounts_From",
            schema: "spn",
            table: "MemberAmounts",
            columns: new[] { "MemberId", "EffectiveFrom" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_NeedCosts_Need",
            schema: "spn",
            table: "NeedCosts",
            columns: new[] { "NeedId", "Kind", "EffectiveFrom" });

        migrationBuilder.CreateIndex(
            name: "UX_NeedCosts_Proposed",
            schema: "spn",
            table: "NeedCosts",
            columns: new[] { "NeedId", "Kind" },
            unique: true,
            filter: "\"Status\" = 1");

        migrationBuilder.CreateIndex(
            name: "IX_Needs_DurationTypeId",
            schema: "spn",
            table: "Needs",
            column: "DurationTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_SpnNeeds_FamilyId",
            schema: "spn",
            table: "Needs",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "IX_SpnNeeds_Status",
            schema: "spn",
            table: "Needs",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "UX_SpnNeeds_Number",
            schema: "spn",
            table: "Needs",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_OrderLines_FamilyId",
            schema: "spn",
            table: "OrderLines",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "IX_OrderLines_Member",
            schema: "spn",
            table: "OrderLines",
            columns: new[] { "SponsorshipId", "MemberId" });

        migrationBuilder.CreateIndex(
            name: "IX_OrderLines_OrderId",
            schema: "spn",
            table: "OrderLines",
            column: "OrderId");

        migrationBuilder.CreateIndex(
            name: "UX_OrderLines_Due_Live",
            schema: "spn",
            table: "OrderLines",
            columns: new[] { "AssignmentId", "DueDate" },
            unique: true,
            filter: "\"IsLiveLine\"");

        migrationBuilder.CreateIndex(
            name: "IX_Orders_Fund",
            schema: "spn",
            table: "Orders",
            columns: new[] { "FundId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_Orders_SponsorshipId",
            schema: "spn",
            table: "Orders",
            column: "SponsorshipId");

        migrationBuilder.CreateIndex(
            name: "UX_Orders_Number",
            schema: "spn",
            table: "Orders",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Payments_Fund",
            schema: "spn",
            table: "Payments",
            columns: new[] { "FundId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_Payments_Member",
            schema: "spn",
            table: "Payments",
            columns: new[] { "SponsorshipId", "MemberId" });

        migrationBuilder.CreateIndex(
            name: "IX_Payments_MemberId",
            schema: "spn",
            table: "Payments",
            column: "MemberId");

        migrationBuilder.CreateIndex(
            name: "IX_Payments_SupplierId",
            schema: "spn",
            table: "Payments",
            column: "SupplierId");

        migrationBuilder.CreateIndex(
            name: "UX_Payments_Number",
            schema: "spn",
            table: "Payments",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SponsorshipMembers_DurationTypeId",
            schema: "spn",
            table: "SponsorshipMembers",
            column: "DurationTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_SponsorshipMembers_SupplierId",
            schema: "spn",
            table: "SponsorshipMembers",
            column: "SupplierId");

        migrationBuilder.CreateIndex(
            name: "UX_SponsorshipMembers_Live",
            schema: "spn",
            table: "SponsorshipMembers",
            columns: new[] { "SponsorshipId", "SupplierId" },
            unique: true,
            filter: "\"Status\" = 1");

        migrationBuilder.CreateIndex(
            name: "IX_Sponsorships_FundId",
            schema: "spn",
            table: "Sponsorships",
            column: "FundId");

        migrationBuilder.CreateIndex(
            name: "UX_Sponsorships_Number",
            schema: "spn",
            table: "Sponsorships",
            column: "Number",
            unique: true);

        // SPN: the number sequences (SNE_/SPS_/SPP_/SPO_ + 6 digits, DocumentNumbering's spn overload).
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS spn.sne_number_seq START 1;");
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS spn.sps_number_seq START 1;");
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS spn.spp_number_seq START 1;");
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS spn.spo_number_seq START 1;");

        // The seeded periods (monthly is the default, DurationType.MonthlyId) and the one settings row.
        migrationBuilder.Sql("""
            INSERT INTO spn."DurationTypes" ("Id", "NameAr", "Unit", "Every", "SortOrder", "IsActive", "CreatedAtUtc")
            VALUES
              ('01930000-0000-7000-8000-000000000001', 'أسبوعي', 2, 1, 1, true, now()),
              ('01930000-0000-7000-8000-000000000002', 'شهري', 3, 1, 2, true, now()),
              ('01930000-0000-7000-8000-000000000003', 'ربع سنوي', 3, 3, 3, true, now()),
              ('01930000-0000-7000-8000-000000000004', 'نصف سنوي', 3, 6, 4, true, now()),
              ('01930000-0000-7000-8000-000000000005', 'سنوي', 4, 1, 5, true, now())
            ON CONFLICT ("Id") DO NOTHING;
            """);
        migrationBuilder.Sql("""
            INSERT INTO spn."Settings" ("Id", "MonthSwitchDay", "GraceDays", "ApprovalLimit")
            VALUES ('01930000-0000-7000-8000-0000000000aa', 20, 0, 0)
            ON CONFLICT ("Id") DO NOTHING;
            """);

        // «سجل»: spn."Events" is insert-only (row + TRUNCATE triggers, REVOKE; 99-grants.sql mirrors it).
        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION spn.events_immutable() RETURNS trigger LANGUAGE plpgsql AS $fn$
            BEGIN
                RAISE EXCEPTION 'spn.Events is insert-only';
            END;
            $fn$;
            """);
        migrationBuilder.Sql("""
            CREATE TRIGGER trg_spn_events_immutable BEFORE UPDATE OR DELETE ON spn."Events"
                FOR EACH ROW EXECUTE FUNCTION spn.events_immutable();
            """);
        migrationBuilder.Sql("""
            CREATE TRIGGER trg_spn_events_no_truncate BEFORE TRUNCATE ON spn."Events"
                FOR EACH STATEMENT EXECUTE FUNCTION spn.events_immutable();
            """);
        migrationBuilder.Sql("""REVOKE UPDATE, DELETE ON spn."Events" FROM PUBLIC;""");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS spn.events_immutable() CASCADE;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS spn.sne_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS spn.sps_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS spn.spp_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS spn.spo_number_seq;");

        migrationBuilder.DropTable(
            name: "Events",
            schema: "spn");

        migrationBuilder.DropTable(
            name: "MemberAmounts",
            schema: "spn");

        migrationBuilder.DropTable(
            name: "NeedCosts",
            schema: "spn");

        migrationBuilder.DropTable(
            name: "OrderLines",
            schema: "spn");

        migrationBuilder.DropTable(
            name: "Payments",
            schema: "spn");

        migrationBuilder.DropTable(
            name: "Settings",
            schema: "spn");

        migrationBuilder.DropTable(
            name: "Assignments",
            schema: "spn");

        migrationBuilder.DropTable(
            name: "Orders",
            schema: "spn");

        migrationBuilder.DropTable(
            name: "Needs",
            schema: "spn");

        migrationBuilder.DropTable(
            name: "SponsorshipMembers",
            schema: "spn");

        migrationBuilder.DropTable(
            name: "DurationTypes",
            schema: "spn");

        migrationBuilder.DropTable(
            name: "Sponsorships",
            schema: "spn");
    }
}
