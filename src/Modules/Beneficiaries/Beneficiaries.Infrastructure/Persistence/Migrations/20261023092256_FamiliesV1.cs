using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <summary>FAM-A1 (FAMILIES-PLAN §2, §5; FAM-A0 R2, M6): beneficiaries become families. Hand-ordered: the new tables and
/// columns, the seeded lookups, ONE head member per beneficiary (normalised national id, the owner-approved duplicate
/// rule, gender from digit 13), the proof (counts, one active head per family, EXCEPT both ways = 0, the duplicate
/// notes) - and only then the drop of <c>Beneficiaries.NationalId</c>/<c>DateOfBirth</c> and their two indexes. No
/// beneficiary row is deleted. Down refuses once families have real members, events or merges.</summary>
public partial class FamiliesV1 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "IncomeSources",
            schema: "ben",
            table: "Beneficiaries",
            type: "character varying(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "IncomeStatusId",
            schema: "ben",
            table: "Beneficiaries",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "MergedIntoId",
            schema: "ben",
            table: "Beneficiaries",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "MonthlyIncome",
            schema: "ben",
            table: "Beneficiaries",
            type: "numeric(12,2)",
            precision: 12,
            scale: 2,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "EducationStatuses",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_EducationStatuses", x => x.Id));

        migrationBuilder.CreateTable(
            name: "FamilyEvents",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                ReasonKind = table.Column<byte>(type: "smallint", nullable: false),
                ReasonText = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                Payload = table.Column<string>(type: "jsonb", nullable: false),
                ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FamilyEvents", x => x.Id);
                table.CheckConstraint("CK_FamilyEvents_Kind", "\"Kind\" BETWEEN 1 AND 7");
                table.CheckConstraint("CK_FamilyEvents_ReasonKind", "\"ReasonKind\" BETWEEN 1 AND 7");
                table.CheckConstraint("CK_FamilyEvents_ReasonText", "char_length(\"ReasonText\") BETWEEN 3 AND 500");
                table.ForeignKey(
                    name: "FK_FamilyEvents_Beneficiaries_FamilyId",
                    column: x => x.FamilyId,
                    principalSchema: "ben",
                    principalTable: "Beneficiaries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "HealthStatuses",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_HealthStatuses", x => x.Id));

        migrationBuilder.CreateTable(
            name: "IncomeStatuses",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_IncomeStatuses", x => x.Id));

        migrationBuilder.CreateTable(
            name: "WorkStatuses",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_WorkStatuses", x => x.Id));

        migrationBuilder.CreateTable(
            name: "FamilyMembers",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                MemberNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                FullNameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                Relation = table.Column<byte>(type: "smallint", nullable: false),
                RelationOther = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                IsHead = table.Column<bool>(type: "boolean", nullable: false),
                Gender = table.Column<byte>(type: "smallint", nullable: true),
                NationalId = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                DateOfBirth = table.Column<DateOnly>(type: "date", nullable: true),
                Phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                IsOrphan = table.Column<bool>(type: "boolean", nullable: false),
                EducationStatusId = table.Column<Guid>(type: "uuid", nullable: true),
                EducationDetail = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                WorkStatusId = table.Column<Guid>(type: "uuid", nullable: true),
                Occupation = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                HealthStatusId = table.Column<Guid>(type: "uuid", nullable: true),
                HasDisability = table.Column<bool>(type: "boolean", nullable: false),
                HealthNotes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                StatusDate = table.Column<DateOnly>(type: "date", nullable: true),
                StatusReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FamilyMembers", x => x.Id);
                table.CheckConstraint("CK_FamilyMembers_Gender", "\"Gender\" IS NULL OR \"Gender\" IN (1, 2)");
                table.CheckConstraint("CK_FamilyMembers_Head", "NOT \"IsHead\" OR \"Relation\" = 1");
                table.CheckConstraint("CK_FamilyMembers_HeadActive", "NOT \"IsHead\" OR \"Status\" = 1");
                table.CheckConstraint("CK_FamilyMembers_Relation", "\"Relation\" BETWEEN 1 AND 12");
                table.CheckConstraint("CK_FamilyMembers_RelationOther", "\"Relation\" <> 12 OR \"RelationOther\" IS NOT NULL");
                table.CheckConstraint("CK_FamilyMembers_Status", "\"Status\" BETWEEN 1 AND 3");
                table.ForeignKey(
                    name: "FK_FamilyMembers_Beneficiaries_FamilyId",
                    column: x => x.FamilyId,
                    principalSchema: "ben",
                    principalTable: "Beneficiaries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FamilyMembers_EducationStatuses_EducationStatusId",
                    column: x => x.EducationStatusId,
                    principalSchema: "ben",
                    principalTable: "EducationStatuses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FamilyMembers_HealthStatuses_HealthStatusId",
                    column: x => x.HealthStatusId,
                    principalSchema: "ben",
                    principalTable: "HealthStatuses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FamilyMembers_WorkStatuses_WorkStatusId",
                    column: x => x.WorkStatusId,
                    principalSchema: "ben",
                    principalTable: "WorkStatuses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Beneficiaries_IncomeStatusId",
            schema: "ben",
            table: "Beneficiaries",
            column: "IncomeStatusId");

        migrationBuilder.CreateIndex(
            name: "IX_Beneficiaries_MergedIntoId",
            schema: "ben",
            table: "Beneficiaries",
            column: "MergedIntoId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Beneficiaries_MonthlyIncome",
            schema: "ben",
            table: "Beneficiaries",
            sql: "\"MonthlyIncome\" IS NULL OR \"MonthlyIncome\" >= 0");

        migrationBuilder.CreateIndex(
            name: "IX_FamilyEvents_FamilyId_AtUtc",
            schema: "ben",
            table: "FamilyEvents",
            columns: new[] { "FamilyId", "AtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_FamilyMembers_EducationStatusId",
            schema: "ben",
            table: "FamilyMembers",
            column: "EducationStatusId");

        migrationBuilder.CreateIndex(
            name: "IX_FamilyMembers_FamilyId",
            schema: "ben",
            table: "FamilyMembers",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "IX_FamilyMembers_HealthStatusId",
            schema: "ben",
            table: "FamilyMembers",
            column: "HealthStatusId");

        migrationBuilder.CreateIndex(
            name: "IX_FamilyMembers_WorkStatusId",
            schema: "ben",
            table: "FamilyMembers",
            column: "WorkStatusId");

        migrationBuilder.CreateIndex(
            name: "UX_FamilyMembers_ActiveHead",
            schema: "ben",
            table: "FamilyMembers",
            column: "FamilyId",
            unique: true,
            filter: "\"IsHead\" AND \"Status\" = 1");

        migrationBuilder.CreateIndex(
            name: "UX_FamilyMembers_NationalId",
            schema: "ben",
            table: "FamilyMembers",
            column: "NationalId",
            unique: true,
            filter: "\"NationalId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "UX_FamilyMembers_Number",
            schema: "ben",
            table: "FamilyMembers",
            column: "MemberNumber",
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_Beneficiaries_Beneficiaries_MergedIntoId",
            schema: "ben",
            table: "Beneficiaries",
            column: "MergedIntoId",
            principalSchema: "ben",
            principalTable: "Beneficiaries",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_Beneficiaries_IncomeStatuses_IncomeStatusId",
            schema: "ben",
            table: "Beneficiaries",
            column: "IncomeStatusId",
            principalSchema: "ben",
            principalTable: "IncomeStatuses",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        // ---- FAM-A1 (plan §2.3): the four lookups, seeded with fixed ids (renamable, deactivatable - never deleted).
        migrationBuilder.Sql("""
            INSERT INTO ben."EducationStatuses" ("Id", "NameAr", "IsActive", "CreatedAtUtc") VALUES
              ('01a16900-0000-7000-8000-000000010001', 'غير ملتحق', true, now()),
              ('01a16900-0000-7000-8000-000000010002', 'رياض أطفال', true, now()),
              ('01a16900-0000-7000-8000-000000010003', 'ابتدائي', true, now()),
              ('01a16900-0000-7000-8000-000000010004', 'إعدادي', true, now()),
              ('01a16900-0000-7000-8000-000000010005', 'ثانوي', true, now()),
              ('01a16900-0000-7000-8000-000000010006', 'فني / دبلوم', true, now()),
              ('01a16900-0000-7000-8000-000000010007', 'جامعي', true, now()),
              ('01a16900-0000-7000-8000-000000010008', 'دراسات عليا', true, now()),
              ('01a16900-0000-7000-8000-000000010009', 'منقطع عن الدراسة', true, now()),
              ('01a16900-0000-7000-8000-000000010010', 'أمّي', true, now()),
              ('01a16900-0000-7000-8000-000000010011', 'يقرأ ويكتب', true, now());
            """);
        migrationBuilder.Sql("""
            INSERT INTO ben."WorkStatuses" ("Id", "NameAr", "IsActive", "CreatedAtUtc") VALUES
              ('01a16900-0000-7000-8000-000000020001', 'لا يعمل', true, now()),
              ('01a16900-0000-7000-8000-000000020002', 'يعمل بأجر منتظم', true, now()),
              ('01a16900-0000-7000-8000-000000020003', 'عمالة غير منتظمة', true, now()),
              ('01a16900-0000-7000-8000-000000020004', 'عمل حر', true, now()),
              ('01a16900-0000-7000-8000-000000020005', 'طالب', true, now()),
              ('01a16900-0000-7000-8000-000000020006', 'ربة منزل', true, now()),
              ('01a16900-0000-7000-8000-000000020007', 'متقاعد / معاش', true, now()),
              ('01a16900-0000-7000-8000-000000020008', 'غير قادر على العمل', true, now());
            """);
        migrationBuilder.Sql("""
            INSERT INTO ben."HealthStatuses" ("Id", "NameAr", "IsActive", "CreatedAtUtc") VALUES
              ('01a16900-0000-7000-8000-000000030001', 'سليم', true, now()),
              ('01a16900-0000-7000-8000-000000030002', 'مرض مزمن', true, now()),
              ('01a16900-0000-7000-8000-000000030003', 'إعاقة', true, now()),
              ('01a16900-0000-7000-8000-000000030004', 'مرض يحتاج علاجًا مستمرًا', true, now()),
              ('01a16900-0000-7000-8000-000000030005', 'كبير سن يحتاج رعاية', true, now());
            """);
        migrationBuilder.Sql("""
            INSERT INTO ben."IncomeStatuses" ("Id", "NameAr", "IsActive", "CreatedAtUtc") VALUES
              ('01a16900-0000-7000-8000-000000040001', 'بلا دخل', true, now()),
              ('01a16900-0000-7000-8000-000000040002', 'دخل غير منتظم', true, now()),
              ('01a16900-0000-7000-8000-000000040003', 'أقل من الحد الأدنى', true, now()),
              ('01a16900-0000-7000-8000-000000040004', 'دخل محدود', true, now()),
              ('01a16900-0000-7000-8000-000000040005', 'دخل كافٍ', true, now());
            """);

        // ---- FamilyEvents is insert-only (the fin.ContactLog shape). The ONE exception is the BS-A4 family delete
        // (FAM-A4, R12): it sets ben.family_delete = <that family's id> for its own transaction (SET LOCAL), and only
        // that family's rows may then be deleted. Never UPDATE, never TRUNCATE. REVOKE UPDATE only - the delete needs
        // DELETE for the application role, so this table is deliberately not in check-ledgers' "UPDATE, DELETE" list.
        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION ben.family_events_immutable() RETURNS trigger AS $$
            BEGIN
                IF TG_OP = 'DELETE' AND current_setting('ben.family_delete', true) = OLD."FamilyId"::text THEN
                    RETURN OLD;
                END IF;
                RAISE EXCEPTION 'ben.FamilyEvents is insert-only; UPDATE, DELETE and TRUNCATE are not permitted.';
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql("""
            CREATE TRIGGER trg_family_events_immutable
            BEFORE UPDATE OR DELETE ON ben."FamilyEvents"
            FOR EACH ROW EXECUTE FUNCTION ben.family_events_immutable();
            """);
        migrationBuilder.Sql("""
            CREATE TRIGGER trg_family_events_no_truncate
            BEFORE TRUNCATE ON ben."FamilyEvents"
            FOR EACH STATEMENT EXECUTE FUNCTION ben.family_events_immutable();
            """);
        migrationBuilder.Sql("REVOKE UPDATE ON ben.\"FamilyEvents\" FROM PUBLIC;");

        // ---- the member number sequence: BEN_FAM_000001, global, the number stays with the person across moves.
        migrationBuilder.Sql("CREATE SEQUENCE ben.ben_fam_number_seq AS bigint START WITH 1;");

        // ---- plan §5 step 2: ONE head member per beneficiary, numbered in BeneficiaryNumber order. National ids are
        // stored NORMALISED (FAM-A0 R2: btrim -> Arabic-Indic/Persian digits -> strip non-digits -> '' = null, the SQL
        // twin of EgyptianNationalId.Normalize). The owner-approved duplicate rule (plan §5): within a normalised id,
        // the active row keeps it (else the latest registered, then the latest number); every other copy's head gets
        // NationalId = null and the note «رقم قومي مكرر مع BEN_x: <as typed>». Where normalisation changed the value,
        // the note also keeps it as typed - no character of a beneficiary's data is lost. Gender: national-id digit
        // 13 only when the normalised id parses under EgyptianNationalId.TryParse's exact rules (FAM-A0 M6).
        migrationBuilder.Sql("""
            WITH src AS (
                SELECT b."Id", b."BeneficiaryNumber", b."FullNameAr", b."NationalId" AS raw, b."DateOfBirth", b."Phone",
                       b."IsActive", b."RegisteredOn", nullif(regexp_replace(translate(btrim(b."NationalId"), '٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹', '01234567890123456789'), '[^0-9]', '', 'g'), '') AS nid
                FROM ben."Beneficiaries" b),
            ranked AS (
                SELECT s.*,
                       row_number() OVER (PARTITION BY s.nid ORDER BY s."IsActive" DESC, s."RegisteredOn" DESC,
                                          length(s."BeneficiaryNumber") DESC, s."BeneficiaryNumber" DESC) AS rn,
                       first_value(s."BeneficiaryNumber") OVER (PARTITION BY s.nid ORDER BY s."IsActive" DESC, s."RegisteredOn" DESC,
                                          length(s."BeneficiaryNumber") DESC, s."BeneficiaryNumber" DESC) AS keeper,
                       CASE WHEN s.nid !~ '^[0-9]{14}$' THEN false
                    WHEN substr(s.nid, 1, 1) NOT IN ('2', '3') THEN false
                    WHEN substr(s.nid, 4, 2)::int NOT BETWEEN 1 AND 12 THEN false
                    WHEN substr(s.nid, 6, 2)::int < 1
                         OR substr(s.nid, 6, 2)::int > extract(day from (make_date(
                                (CASE substr(s.nid, 1, 1) WHEN '2' THEN 1900 ELSE 2000 END) + substr(s.nid, 2, 2)::int,
                                substr(s.nid, 4, 2)::int, 1) + interval '1 month - 1 day'))::int THEN false
                    WHEN make_date((CASE substr(s.nid, 1, 1) WHEN '2' THEN 1900 ELSE 2000 END) + substr(s.nid, 2, 2)::int,
                                   substr(s.nid, 4, 2)::int, substr(s.nid, 6, 2)::int) > (now() AT TIME ZONE 'Africa/Cairo')::date THEN false
                    WHEN substr(s.nid, 8, 2)::int NOT IN (1,2,3,4,11,12,13,14,15,16,17,18,19,21,22,23,24,25,26,27,28,29,31,32,33,34,35,88) THEN false
                    ELSE true END AS parses
                FROM src s),
            expected AS (
                SELECT r.*,
                       CASE WHEN r.nid IS NULL OR r.rn = 1 THEN r.nid END AS member_nid,
                       nullif(concat_ws('؛ ',
                           CASE WHEN r.nid IS NOT NULL AND r.rn > 1 THEN 'رقم قومي مكرر مع ' || r.keeper || ': ' || r.raw END,
                           CASE WHEN r.raw IS NOT NULL AND r.raw IS DISTINCT FROM r.nid THEN 'الرقم القومي كما سُجّل: ' || r.raw END), '') AS note
                FROM ranked r)
            INSERT INTO ben."FamilyMembers" (
                "Id", "FamilyId", "MemberNumber", "FullNameAr", "Relation", "RelationOther", "IsHead", "Gender", "NationalId",
                "DateOfBirth", "Phone", "IsOrphan", "HasDisability", "Status", "Notes", "IsActive", "CreatedAtUtc")
            SELECT gen_random_uuid(), e."Id",
                   'BEN_FAM_' || lpad((row_number() OVER (ORDER BY length(e."BeneficiaryNumber"), e."BeneficiaryNumber"))::text, 6, '0'),
                   e."FullNameAr", 1, NULL, true,
                   CASE WHEN e.member_nid IS NOT NULL AND e.parses THEN CASE WHEN substr(e.nid, 13, 1)::int % 2 = 0 THEN 2 ELSE 1 END END,
                   e.member_nid, e."DateOfBirth", e."Phone", false, false, 1, e.note, true, now()
            FROM expected e;

            -- A DO block, not a bare SELECT: the idempotent migration script runs this inside PL/pgSQL, where a SELECT
            -- with no destination is an error (found by cloud-fresh-check.sh).
            DO $seq$ BEGIN
                PERFORM setval('ben.ben_fam_number_seq', greatest((SELECT count(*) FROM ben."FamilyMembers"), 1),
                               (SELECT count(*) FROM ben."FamilyMembers") > 0);
            END $seq$;
            """);

        // ---- plan §5 step 4: the proof BEFORE anything is dropped. Any failure aborts the whole migration (one
        // transaction), so the beneficiaries' national id and date of birth stay where they were.
        migrationBuilder.Sql("""
            DO $$
            DECLARE beneficiaries bigint; members bigint; bad_heads bigint; missing bigint; extra bigint; notes_expected bigint; notes_found bigint;
            BEGIN
                SELECT count(*) INTO beneficiaries FROM ben."Beneficiaries";
                SELECT count(*) INTO members FROM ben."FamilyMembers";
                IF members <> beneficiaries THEN
                    RAISE EXCEPTION 'FamiliesV1 proof: % members for % beneficiaries', members, beneficiaries;
                END IF;

                SELECT count(*) INTO bad_heads FROM ben."Beneficiaries" b
                WHERE (SELECT count(*) FROM ben."FamilyMembers" m WHERE m."FamilyId" = b."Id" AND m."IsHead" AND m."Status" = 1) <> 1;
                IF bad_heads <> 0 THEN
                    RAISE EXCEPTION 'FamiliesV1 proof: % families without exactly one active head', bad_heads;
                END IF;

                WITH src AS (
                SELECT b."Id", b."BeneficiaryNumber", b."FullNameAr", b."NationalId" AS raw, b."DateOfBirth", b."Phone",
                       b."IsActive", b."RegisteredOn", nullif(regexp_replace(translate(btrim(b."NationalId"), '٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹', '01234567890123456789'), '[^0-9]', '', 'g'), '') AS nid
                FROM ben."Beneficiaries" b),
            ranked AS (
                SELECT s.*,
                       row_number() OVER (PARTITION BY s.nid ORDER BY s."IsActive" DESC, s."RegisteredOn" DESC,
                                          length(s."BeneficiaryNumber") DESC, s."BeneficiaryNumber" DESC) AS rn,
                       first_value(s."BeneficiaryNumber") OVER (PARTITION BY s.nid ORDER BY s."IsActive" DESC, s."RegisteredOn" DESC,
                                          length(s."BeneficiaryNumber") DESC, s."BeneficiaryNumber" DESC) AS keeper,
                       CASE WHEN s.nid !~ '^[0-9]{14}$' THEN false
                    WHEN substr(s.nid, 1, 1) NOT IN ('2', '3') THEN false
                    WHEN substr(s.nid, 4, 2)::int NOT BETWEEN 1 AND 12 THEN false
                    WHEN substr(s.nid, 6, 2)::int < 1
                         OR substr(s.nid, 6, 2)::int > extract(day from (make_date(
                                (CASE substr(s.nid, 1, 1) WHEN '2' THEN 1900 ELSE 2000 END) + substr(s.nid, 2, 2)::int,
                                substr(s.nid, 4, 2)::int, 1) + interval '1 month - 1 day'))::int THEN false
                    WHEN make_date((CASE substr(s.nid, 1, 1) WHEN '2' THEN 1900 ELSE 2000 END) + substr(s.nid, 2, 2)::int,
                                   substr(s.nid, 4, 2)::int, substr(s.nid, 6, 2)::int) > (now() AT TIME ZONE 'Africa/Cairo')::date THEN false
                    WHEN substr(s.nid, 8, 2)::int NOT IN (1,2,3,4,11,12,13,14,15,16,17,18,19,21,22,23,24,25,26,27,28,29,31,32,33,34,35,88) THEN false
                    ELSE true END AS parses
                FROM src s),
            expected AS (
                SELECT r.*,
                       CASE WHEN r.nid IS NULL OR r.rn = 1 THEN r.nid END AS member_nid,
                       nullif(concat_ws('؛ ',
                           CASE WHEN r.nid IS NOT NULL AND r.rn > 1 THEN 'رقم قومي مكرر مع ' || r.keeper || ': ' || r.raw END,
                           CASE WHEN r.raw IS NOT NULL AND r.raw IS DISTINCT FROM r.nid THEN 'الرقم القومي كما سُجّل: ' || r.raw END), '') AS note
                FROM ranked r)
                SELECT count(*) INTO missing FROM (
                    SELECT "Id", "FullNameAr", member_nid, "DateOfBirth", "Phone", note FROM expected
                    EXCEPT
                    SELECT "FamilyId", "FullNameAr", "NationalId", "DateOfBirth", "Phone", "Notes" FROM ben."FamilyMembers") d;

                WITH src AS (
                SELECT b."Id", b."BeneficiaryNumber", b."FullNameAr", b."NationalId" AS raw, b."DateOfBirth", b."Phone",
                       b."IsActive", b."RegisteredOn", nullif(regexp_replace(translate(btrim(b."NationalId"), '٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹', '01234567890123456789'), '[^0-9]', '', 'g'), '') AS nid
                FROM ben."Beneficiaries" b),
            ranked AS (
                SELECT s.*,
                       row_number() OVER (PARTITION BY s.nid ORDER BY s."IsActive" DESC, s."RegisteredOn" DESC,
                                          length(s."BeneficiaryNumber") DESC, s."BeneficiaryNumber" DESC) AS rn,
                       first_value(s."BeneficiaryNumber") OVER (PARTITION BY s.nid ORDER BY s."IsActive" DESC, s."RegisteredOn" DESC,
                                          length(s."BeneficiaryNumber") DESC, s."BeneficiaryNumber" DESC) AS keeper,
                       CASE WHEN s.nid !~ '^[0-9]{14}$' THEN false
                    WHEN substr(s.nid, 1, 1) NOT IN ('2', '3') THEN false
                    WHEN substr(s.nid, 4, 2)::int NOT BETWEEN 1 AND 12 THEN false
                    WHEN substr(s.nid, 6, 2)::int < 1
                         OR substr(s.nid, 6, 2)::int > extract(day from (make_date(
                                (CASE substr(s.nid, 1, 1) WHEN '2' THEN 1900 ELSE 2000 END) + substr(s.nid, 2, 2)::int,
                                substr(s.nid, 4, 2)::int, 1) + interval '1 month - 1 day'))::int THEN false
                    WHEN make_date((CASE substr(s.nid, 1, 1) WHEN '2' THEN 1900 ELSE 2000 END) + substr(s.nid, 2, 2)::int,
                                   substr(s.nid, 4, 2)::int, substr(s.nid, 6, 2)::int) > (now() AT TIME ZONE 'Africa/Cairo')::date THEN false
                    WHEN substr(s.nid, 8, 2)::int NOT IN (1,2,3,4,11,12,13,14,15,16,17,18,19,21,22,23,24,25,26,27,28,29,31,32,33,34,35,88) THEN false
                    ELSE true END AS parses
                FROM src s),
            expected AS (
                SELECT r.*,
                       CASE WHEN r.nid IS NULL OR r.rn = 1 THEN r.nid END AS member_nid,
                       nullif(concat_ws('؛ ',
                           CASE WHEN r.nid IS NOT NULL AND r.rn > 1 THEN 'رقم قومي مكرر مع ' || r.keeper || ': ' || r.raw END,
                           CASE WHEN r.raw IS NOT NULL AND r.raw IS DISTINCT FROM r.nid THEN 'الرقم القومي كما سُجّل: ' || r.raw END), '') AS note
                FROM ranked r)
                SELECT count(*) INTO extra FROM (
                    SELECT "FamilyId", "FullNameAr", "NationalId", "DateOfBirth", "Phone", "Notes" FROM ben."FamilyMembers"
                    EXCEPT
                    SELECT "Id", "FullNameAr", member_nid, "DateOfBirth", "Phone", note FROM expected) d;
                IF missing <> 0 OR extra <> 0 THEN
                    RAISE EXCEPTION 'FamiliesV1 proof: EXCEPT beneficiaries->members % rows, members->beneficiaries % rows', missing, extra;
                END IF;

                WITH src AS (
                SELECT b."Id", b."BeneficiaryNumber", b."FullNameAr", b."NationalId" AS raw, b."DateOfBirth", b."Phone",
                       b."IsActive", b."RegisteredOn", nullif(regexp_replace(translate(btrim(b."NationalId"), '٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹', '01234567890123456789'), '[^0-9]', '', 'g'), '') AS nid
                FROM ben."Beneficiaries" b),
            ranked AS (
                SELECT s.*,
                       row_number() OVER (PARTITION BY s.nid ORDER BY s."IsActive" DESC, s."RegisteredOn" DESC,
                                          length(s."BeneficiaryNumber") DESC, s."BeneficiaryNumber" DESC) AS rn,
                       first_value(s."BeneficiaryNumber") OVER (PARTITION BY s.nid ORDER BY s."IsActive" DESC, s."RegisteredOn" DESC,
                                          length(s."BeneficiaryNumber") DESC, s."BeneficiaryNumber" DESC) AS keeper,
                       CASE WHEN s.nid !~ '^[0-9]{14}$' THEN false
                    WHEN substr(s.nid, 1, 1) NOT IN ('2', '3') THEN false
                    WHEN substr(s.nid, 4, 2)::int NOT BETWEEN 1 AND 12 THEN false
                    WHEN substr(s.nid, 6, 2)::int < 1
                         OR substr(s.nid, 6, 2)::int > extract(day from (make_date(
                                (CASE substr(s.nid, 1, 1) WHEN '2' THEN 1900 ELSE 2000 END) + substr(s.nid, 2, 2)::int,
                                substr(s.nid, 4, 2)::int, 1) + interval '1 month - 1 day'))::int THEN false
                    WHEN make_date((CASE substr(s.nid, 1, 1) WHEN '2' THEN 1900 ELSE 2000 END) + substr(s.nid, 2, 2)::int,
                                   substr(s.nid, 4, 2)::int, substr(s.nid, 6, 2)::int) > (now() AT TIME ZONE 'Africa/Cairo')::date THEN false
                    WHEN substr(s.nid, 8, 2)::int NOT IN (1,2,3,4,11,12,13,14,15,16,17,18,19,21,22,23,24,25,26,27,28,29,31,32,33,34,35,88) THEN false
                    ELSE true END AS parses
                FROM src s),
            expected AS (
                SELECT r.*,
                       CASE WHEN r.nid IS NULL OR r.rn = 1 THEN r.nid END AS member_nid,
                       nullif(concat_ws('؛ ',
                           CASE WHEN r.nid IS NOT NULL AND r.rn > 1 THEN 'رقم قومي مكرر مع ' || r.keeper || ': ' || r.raw END,
                           CASE WHEN r.raw IS NOT NULL AND r.raw IS DISTINCT FROM r.nid THEN 'الرقم القومي كما سُجّل: ' || r.raw END), '') AS note
                FROM ranked r)
                SELECT count(*) INTO notes_expected FROM expected WHERE nid IS NOT NULL AND rn > 1;
                SELECT count(*) INTO notes_found FROM ben."FamilyMembers" WHERE "Notes" LIKE 'رقم قومي مكرر مع %';
                IF notes_expected <> notes_found THEN
                    RAISE EXCEPTION 'FamiliesV1 proof: % duplicate notes expected, % found', notes_expected, notes_found;
                END IF;

                RAISE NOTICE 'FamiliesV1 proof: % beneficiaries -> % head members, one active head each, EXCEPT both ways 0, % duplicate notes',
                    beneficiaries, members, notes_found;
            END $$;
            """);

        // ---- plan §5 step 5: only now drop the identity columns and both national-id indexes (Inventory's InitialInv).
        migrationBuilder.DropIndex(
            name: "IX_Beneficiaries_NationalId_Search",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropIndex(
            name: "UX_Beneficiaries_NationalId",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropColumn(
            name: "DateOfBirth",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropColumn(
            name: "NationalId",
            schema: "ben",
            table: "Beneficiaries");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // ---- FAMILY DATA PROTECTION: Down would lose every non-head member, every family event and every member note -
        // including the duplicate-id and as-typed notes FamiliesV1 itself wrote. It refuses unless the database still
        // holds a shape it can return losslessly (heads only, no notes, no events, no merges); the full
        // way back is the pre-FAM dump (pg_dump -Fc) and ben_identity_backup.csv. When it does run, every head has no
        // note, so its stored (normalised) national id is exactly what was typed.
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM ben."FamilyMembers" WHERE NOT "IsHead" OR "Notes" IS NOT NULL)
                   OR EXISTS (SELECT 1 FROM ben."FamilyEvents")
                   OR EXISTS (SELECT 1 FROM ben."Beneficiaries" WHERE "MergedIntoId" IS NOT NULL) THEN
                    RAISE EXCEPTION 'FamiliesV1.Down: families have members, notes, events or merges - restore the pre-FAM dump instead';
                END IF;
            END $$;
            """);

        migrationBuilder.AddColumn<DateOnly>(
            name: "DateOfBirth",
            schema: "ben",
            table: "Beneficiaries",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NationalId",
            schema: "ben",
            table: "Beneficiaries",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);


        migrationBuilder.Sql("""
            UPDATE ben."Beneficiaries" b SET "NationalId" = m."NationalId", "DateOfBirth" = m."DateOfBirth"
            FROM ben."FamilyMembers" m WHERE m."FamilyId" = b."Id" AND m."IsHead";
            """);

        migrationBuilder.CreateIndex(
            name: "IX_Beneficiaries_NationalId_Search",
            schema: "ben",
            table: "Beneficiaries",
            column: "NationalId");

        migrationBuilder.CreateIndex(
            name: "UX_Beneficiaries_NationalId",
            schema: "ben",
            table: "Beneficiaries",
            column: "NationalId",
            unique: true,
            filter: "\"NationalId\" IS NOT NULL AND \"IsActive\"");

        migrationBuilder.DropForeignKey(
            name: "FK_Beneficiaries_Beneficiaries_MergedIntoId",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropForeignKey(
            name: "FK_Beneficiaries_IncomeStatuses_IncomeStatusId",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropTable(
            name: "FamilyEvents",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "FamilyMembers",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "IncomeStatuses",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "EducationStatuses",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "HealthStatuses",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "WorkStatuses",
            schema: "ben");

        migrationBuilder.DropIndex(
            name: "IX_Beneficiaries_IncomeStatusId",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropIndex(
            name: "IX_Beneficiaries_MergedIntoId",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Beneficiaries_MonthlyIncome",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropColumn(
            name: "IncomeSources",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropColumn(
            name: "IncomeStatusId",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropColumn(
            name: "MergedIntoId",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.DropColumn(
            name: "MonthlyIncome",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS ben.ben_fam_number_seq;");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS ben.family_events_immutable();");
    }
}
