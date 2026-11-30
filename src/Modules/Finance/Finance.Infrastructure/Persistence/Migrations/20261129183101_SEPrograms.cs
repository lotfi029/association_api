using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SEPrograms : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Programs",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                SupportsCash = table.Column<bool>(type: "boolean", nullable: false),
                SupportsGoods = table.Column<bool>(type: "boolean", nullable: false),
                AllowsCashSubstitution = table.Column<bool>(type: "boolean", nullable: false),
                LeadTimeDays = table.Column<int>(type: "integer", nullable: false),
                TargetFamilies = table.Column<int>(type: "integer", nullable: true),
                MonthlyBudget = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                EligibleCaseTypeIds = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                EligiblePriorityIds = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                MaxMonthlyIncome = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                IsDefault = table.Column<bool>(type: "boolean", nullable: false),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                ActivatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ClosedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CloseReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Programs", x => x.Id);
                table.CheckConstraint("CK_Programs_Dates", "\"EndDate\" IS NULL OR \"EndDate\" >= \"StartDate\"");
                table.CheckConstraint("CK_Programs_Kind", "\"SupportsCash\" OR \"SupportsGoods\"");
                table.CheckConstraint("CK_Programs_LeadTime", "\"LeadTimeDays\" BETWEEN 0 AND 90");
                table.CheckConstraint("CK_Programs_Status", "\"Status\" BETWEEN 1 AND 4");
                table.ForeignKey(
                    name: "FK_Programs_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProgramEnrollments",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                NeedLineId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                JoinedOn = table.Column<DateOnly>(type: "date", nullable: true),
                WaitingSince = table.Column<DateOnly>(type: "date", nullable: true),
                ExitedOn = table.Column<DateOnly>(type: "date", nullable: true),
                ExitReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ExitSettlement = table.Column<byte>(type: "smallint", nullable: true),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProgramEnrollments", x => x.Id);
                table.CheckConstraint("CK_ProgramEnrollments_Exit", "(\"Status\" = 4) = (\"ExitedOn\" IS NOT NULL) AND (\"ExitSettlement\" IS NULL OR \"ExitSettlement\" BETWEEN 1 AND 2)");
                table.CheckConstraint("CK_ProgramEnrollments_Status", "\"Status\" BETWEEN 1 AND 4");
                table.ForeignKey(
                    name: "FK_ProgramEnrollments_Programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "fin",
                    principalTable: "Programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProgramEnrollments_Sponsorships_SponsorshipId",
                    column: x => x.SponsorshipId,
                    principalSchema: "fin",
                    principalTable: "Sponsorships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProgramEvents",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: true),
                Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProgramEvents", x => x.Id);
                table.CheckConstraint("CK_ProgramEvents_Kind", "\"Kind\" BETWEEN 1 AND 18");
                table.ForeignKey(
                    name: "FK_ProgramEvents_Programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "fin",
                    principalTable: "Programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProgramItems",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                Price = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProgramItems", x => x.Id);
                table.CheckConstraint("CK_ProgramItems_Price", "\"Price\" IS NULL OR \"Price\" > 0");
                table.ForeignKey(
                    name: "FK_ProgramItems_Programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "fin",
                    principalTable: "Programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProgramSponsors",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorSupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                MonthlyAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                StartMonth = table.Column<DateOnly>(type: "date", nullable: false),
                EndMonth = table.Column<DateOnly>(type: "date", nullable: true),
                IsEarmarked = table.Column<bool>(type: "boolean", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProgramSponsors", x => x.Id);
                table.CheckConstraint("CK_ProgramSponsors_Amount", "\"MonthlyAmount\" > 0");
                table.CheckConstraint("CK_ProgramSponsors_Kind", "\"Kind\" BETWEEN 1 AND 2");
                table.CheckConstraint("CK_ProgramSponsors_Months", "EXTRACT(DAY FROM \"StartMonth\") = 1 AND (\"EndMonth\" IS NULL OR (EXTRACT(DAY FROM \"EndMonth\") = 1 AND \"EndMonth\" >= \"StartMonth\"))");
                table.CheckConstraint("CK_ProgramSponsors_Status", "\"Status\" BETWEEN 1 AND 3");
                table.ForeignKey(
                    name: "FK_ProgramSponsors_Programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "fin",
                    principalTable: "Programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProgramSponsors_Sponsorships_SponsorshipId",
                    column: x => x.SponsorshipId,
                    principalSchema: "fin",
                    principalTable: "Sponsorships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "EnrollmentShares",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EnrollmentId = table.Column<Guid>(type: "uuid", nullable: false),
                ProgramSponsorId = table.Column<Guid>(type: "uuid", nullable: false),
                Percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EnrollmentShares", x => x.Id);
                table.CheckConstraint("CK_EnrollmentShares_Percent", "\"Percent\" > 0 AND \"Percent\" <= 100");
                table.ForeignKey(
                    name: "FK_EnrollmentShares_ProgramEnrollments_EnrollmentId",
                    column: x => x.EnrollmentId,
                    principalSchema: "fin",
                    principalTable: "ProgramEnrollments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EnrollmentShares_ProgramSponsors_ProgramSponsorId",
                    column: x => x.ProgramSponsorId,
                    principalSchema: "fin",
                    principalTable: "ProgramSponsors",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EnrollmentShares_ProgramSponsorId",
            schema: "fin",
            table: "EnrollmentShares",
            column: "ProgramSponsorId");

        migrationBuilder.CreateIndex(
            name: "UX_EnrollmentShares_Live",
            schema: "fin",
            table: "EnrollmentShares",
            columns: new[] { "EnrollmentId", "ProgramSponsorId" },
            unique: true,
            filter: "\"IsActive\"");

        migrationBuilder.CreateIndex(
            name: "IX_ProgramEnrollments_FamilyId",
            schema: "fin",
            table: "ProgramEnrollments",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "IX_ProgramEnrollments_ProgramId_Status",
            schema: "fin",
            table: "ProgramEnrollments",
            columns: new[] { "ProgramId", "Status" });

        migrationBuilder.CreateIndex(
            name: "UX_ProgramEnrollments_Live",
            schema: "fin",
            table: "ProgramEnrollments",
            columns: new[] { "ProgramId", "FamilyId", "BeneficiaryId" },
            unique: true,
            filter: "\"Status\" <> 4 AND \"SponsorshipId\" IS NULL")
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "UX_ProgramEnrollments_Sponsorship",
            schema: "fin",
            table: "ProgramEnrollments",
            column: "SponsorshipId",
            unique: true,
            filter: "\"SponsorshipId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ProgramEvents_ProgramId_AtUtc",
            schema: "fin",
            table: "ProgramEvents",
            columns: new[] { "ProgramId", "AtUtc" });

        migrationBuilder.CreateIndex(
            name: "UX_ProgramItems_Live",
            schema: "fin",
            table: "ProgramItems",
            columns: new[] { "ProgramId", "ItemId" },
            unique: true,
            filter: "\"IsActive\"");

        migrationBuilder.CreateIndex(
            name: "IX_Programs_NameAr",
            schema: "fin",
            table: "Programs",
            column: "NameAr",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Programs_Number",
            schema: "fin",
            table: "Programs",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Programs_Status",
            schema: "fin",
            table: "Programs",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "UX_Programs_DefaultPerFund",
            schema: "fin",
            table: "Programs",
            column: "FundId",
            unique: true,
            filter: "\"IsDefault\" AND \"Status\" <> 4");

        migrationBuilder.CreateIndex(
            name: "IX_ProgramSponsors_ProgramId_SponsorSupplierId",
            schema: "fin",
            table: "ProgramSponsors",
            columns: new[] { "ProgramId", "SponsorSupplierId" });

        migrationBuilder.CreateIndex(
            name: "IX_ProgramSponsors_SponsorSupplierId",
            schema: "fin",
            table: "ProgramSponsors",
            column: "SponsorSupplierId");

        migrationBuilder.CreateIndex(
            name: "UX_ProgramSponsors_Sponsorship",
            schema: "fin",
            table: "ProgramSponsors",
            column: "SponsorshipId",
            unique: true,
            filter: "\"SponsorshipId\" IS NOT NULL");

        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS fin.prg_number_seq;");

        // SE-1: the program history is insert-only (the SponsorshipEvents shape).
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION fin.program_events_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION 'fin.ProgramEvents is insert-only; UPDATE, DELETE and TRUNCATE are not permitted.';
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_program_events_immutable
            BEFORE UPDATE OR DELETE ON fin."ProgramEvents"
            FOR EACH ROW EXECUTE FUNCTION fin.program_events_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_program_events_no_truncate
            BEFORE TRUNCATE ON fin."ProgramEvents"
            FOR EACH STATEMENT EXECUTE FUNCTION fin.program_events_immutable();
            """);
        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON fin.\"ProgramEvents\" FROM PUBLIC;");

        // SE-1 (plan, build step 1): every Monthly sponsorship moves into its fund's default program - one commitment and one
        // enrollment (with a 100% share) per sponsorship, linked by SponsorshipId. Checks itself before it commits.
        migrationBuilder.Sql(
            """
            DO $se$
            DECLARE
                f RECORD;
                pid uuid;
                expected int;
                got_s int;
                got_e int;
                got_sh int;
            BEGIN
                FOR f IN
                    SELECT fu."Id", fu."NameAr", MIN(s."StartMonth") AS start_month
                    FROM fin."Funds" fu JOIN fin."Sponsorships" s ON s."FundId" = fu."Id"
                    WHERE s."Model" = 2
                    GROUP BY fu."Id", fu."NameAr"
                LOOP
                    pid := gen_random_uuid();
                    INSERT INTO fin."Programs" ("Id", "Number", "NameAr", "Description", "FundId", "Status", "StartDate", "EndDate",
                        "SupportsCash", "SupportsGoods", "AllowsCashSubstitution", "LeadTimeDays", "TargetFamilies", "MonthlyBudget",
                        "EligibleCaseTypeIds", "EligiblePriorityIds", "MaxMonthlyIncome", "IsDefault", "Notes", "CreatedBy",
                        "ActivatedAtUtc", "ClosedAtUtc", "CloseReason", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
                    VALUES (pid, 'PRG_' || lpad(nextval('fin.prg_number_seq')::text, 6, '0'),
                        left('البرنامج العام - ' || f."NameAr", 200), 'أُنشئ تلقائيًا لنقل الكفالات الشهرية إلى البرامج.', f."Id", 3,
                        COALESCE(f.start_month, CURRENT_DATE), NULL, true, false, false, 7, NULL, NULL, '{}', '{}', NULL, true, NULL,
                        '00000000-0000-0000-0000-000000000000', now(), NULL, NULL, true, now(), NULL);

                    INSERT INTO fin."ProgramSponsors" ("Id", "ProgramId", "SponsorSupplierId", "Kind", "MonthlyAmount", "StartMonth",
                        "EndMonth", "IsEarmarked", "Status", "SponsorshipId", "Notes", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
                    SELECT gen_random_uuid(), pid, s."SponsorSupplierId", 2, COALESCE(s."MonthlyAmount", s."Amount"), s."StartMonth",
                        CASE WHEN s."EndMonth" IS NOT NULL AND s."EndMonth" < s."StartMonth" THEN s."StartMonth" ELSE s."EndMonth" END,
                        true,
                        CASE s."Status" WHEN 3 THEN 2 WHEN 4 THEN 3 WHEN 5 THEN 3 ELSE 1 END,
                        s."Id", NULL, true, now(), NULL
                    FROM fin."Sponsorships" s WHERE s."Model" = 2 AND s."FundId" = f."Id";

                    INSERT INTO fin."ProgramEnrollments" ("Id", "ProgramId", "FamilyId", "BeneficiaryId", "NeedLineId", "Status",
                        "JoinedOn", "WaitingSince", "ExitedOn", "ExitReason", "ExitSettlement", "SponsorshipId", "Notes", "IsActive",
                        "CreatedAtUtc", "UpdatedAtUtc")
                    SELECT gen_random_uuid(), pid, s."FamilyId", s."BeneficiaryId", s."NeedLineId",
                        CASE s."Status" WHEN 1 THEN 1 WHEN 3 THEN 3 WHEN 4 THEN 4 WHEN 5 THEN 4 ELSE 2 END,
                        CASE WHEN s."Status" = 1 THEN NULL ELSE s."StartMonth" END,
                        CASE WHEN s."Status" = 1 THEN CURRENT_DATE ELSE NULL END,
                        CASE WHEN s."Status" IN (4, 5) THEN COALESCE((s."CancelledAtUtc" AT TIME ZONE 'Africa/Cairo')::date,
                            (s."CompletedAtUtc" AT TIME ZONE 'Africa/Cairo')::date, CURRENT_DATE) ELSE NULL END,
                        CASE WHEN s."Status" IN (4, 5) THEN 'انتهت الكفالة المرتبطة' ELSE NULL END,
                        CASE WHEN s."Status" IN (4, 5) THEN 1 ELSE NULL END,
                        s."Id", NULL, true, now(), NULL
                    FROM fin."Sponsorships" s WHERE s."Model" = 2 AND s."FundId" = f."Id";

                    INSERT INTO fin."EnrollmentShares" ("Id", "EnrollmentId", "ProgramSponsorId", "Percent", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
                    SELECT gen_random_uuid(), e."Id", ps."Id", 100, true, now(), NULL
                    FROM fin."ProgramEnrollments" e JOIN fin."ProgramSponsors" ps ON ps."SponsorshipId" = e."SponsorshipId"
                    WHERE e."ProgramId" = pid;

                    INSERT INTO fin."ProgramEvents" ("Id", "ProgramId", "Kind", "SubjectId", "Note", "ByEmployeeId", "AtUtc")
                    VALUES (gen_random_uuid(), pid, 18, NULL, 'نُقلت الكفالات الشهرية إلى البرنامج', NULL, now());
                END LOOP;

                SELECT count(*) INTO expected FROM fin."Sponsorships" WHERE "Model" = 2;
                SELECT count(*) INTO got_s FROM fin."ProgramSponsors" WHERE "SponsorshipId" IS NOT NULL;
                SELECT count(*) INTO got_e FROM fin."ProgramEnrollments" WHERE "SponsorshipId" IS NOT NULL;
                SELECT count(*) INTO got_sh FROM fin."EnrollmentShares" sh JOIN fin."ProgramEnrollments" e ON e."Id" = sh."EnrollmentId"
                    WHERE e."SponsorshipId" IS NOT NULL AND sh."Percent" = 100;
                IF got_s <> expected OR got_e <> expected OR got_sh <> expected THEN
                    RAISE EXCEPTION 'SEPrograms self-check failed: % monthly sponsorships, % commitments, % enrollments, % shares',
                        expected, got_s, got_e, got_sh;
                END IF;
                IF EXISTS (
                    SELECT 1 FROM fin."ProgramSponsors" ps JOIN fin."Sponsorships" s ON s."Id" = ps."SponsorshipId"
                    JOIN fin."Programs" p ON p."Id" = ps."ProgramId"
                    WHERE p."FundId" <> s."FundId" OR ps."SponsorSupplierId" <> s."SponsorSupplierId") THEN
                    RAISE EXCEPTION 'SEPrograms self-check failed: a commitment does not match its sponsorship';
                END IF;
            END $se$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Never drop recorded history: refuse once a program exists that the migration did not create.
        migrationBuilder.Sql(
            """
            DO $se$
            BEGIN
                IF EXISTS (SELECT 1 FROM fin."ProgramEvents" WHERE "Kind" <> 18) THEN
                    RAISE EXCEPTION 'SEPrograms Down refused: programs have history. Restore the pre-SE dump instead.';
                END IF;
            END $se$;
            """);
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_program_events_immutable ON fin.\"ProgramEvents\";");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_program_events_no_truncate ON fin.\"ProgramEvents\";");
        migrationBuilder.DropTable(
            name: "EnrollmentShares",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ProgramEvents",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ProgramItems",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ProgramEnrollments",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ProgramSponsors",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "Programs",
            schema: "fin");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS fin.program_events_immutable();");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS fin.prg_number_seq;");
    }
}
