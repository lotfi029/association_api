using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <summary>
/// FC A1 (FAMILY-MODULE-PLAN §3): the family/person rename, HAND-WRITTEN - the scaffolder would drop and re-create the two
/// swapped tables. RENAMES ONLY (tables, columns, indexes, constraints): no table is dropped or re-created and no row moves,
/// except the two values the plan moves:
/// <list type="bullet">
/// <item><b>the family social status → the head</b> (S1, review F6): the active <c>IsHead</c> person, else the earliest
/// active «رب الأسرة»; a person's non-null value is never overwritten; every family's value is kept first in
/// <c>ben."FamilySocialStatusBackup"</c> (so <c>Down</c> restores the family column exactly), then the column is dropped;</item>
/// <item><b><c>IsActive</c> → <c>Status</c></b>: false → 4 (Inactive), true → 1 (Active); <c>IsActive</c> is then re-added as
/// a STORED GENERATED column (<c>"Status" &lt;&gt; 4</c>, RUN-STATE D-3).</item>
/// </list>
/// <c>UX_Beneficiaries_IdNumber</c> (IdType, NationalId) replaces the FAM national-id index after a duplicate pre-check that
/// aborts the migration (review F7). Missing social statuses and case types are seeded by name with fixed ids (P3, F9).
/// The other modules' column renames are their own <c>FamilyRenameV1</c> migrations.
/// </summary>
public partial class FamilyRenameV1 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
        -- F7: no duplicate under the new key before the index replaces the FAM one
        DO $$
        BEGIN
          IF EXISTS (SELECT 1 FROM ben."FamilyMembers" WHERE "NationalId" IS NOT NULL
                     GROUP BY "NationalId" HAVING count(*) > 1) THEN
            RAISE EXCEPTION 'FamilyRenameV1: duplicate national ids - resolve them before the migration (pre-release-1-checks.sql #3)';
          END IF;
        END $$;

        -- 1) the FAMILY: ben."Beneficiaries" -> ben."Families"
        ALTER TABLE ben."Beneficiaries" RENAME TO "Families";
        ALTER TABLE ben."Families" RENAME COLUMN "BeneficiaryNumber" TO "FamilyNumber";
        ALTER TABLE ben."Families" RENAME COLUMN "FullNameAr" TO "NameAr";
        ALTER TABLE ben."Families" RENAME COLUMN "HouseholdSize" TO "DeclaredHouseholdSize";
        ALTER TABLE ben."Families" RENAME CONSTRAINT "PK_Beneficiaries" TO "PK_Families";
        ALTER TABLE ben."Families" RENAME CONSTRAINT "CK_Beneficiaries_MonthlyIncome" TO "CK_Families_MonthlyIncome";
        ALTER TABLE ben."Families" RENAME CONSTRAINT "FK_Beneficiaries_Beneficiaries_MergedIntoId" TO "FK_Families_Families_MergedIntoId";
        ALTER TABLE ben."Families" RENAME CONSTRAINT "FK_Beneficiaries_BeneficiaryPriorities_PriorityId" TO "FK_Families_BeneficiaryPriorities_PriorityId";
        ALTER TABLE ben."Families" RENAME CONSTRAINT "FK_Beneficiaries_IncomeStatuses_IncomeStatusId" TO "FK_Families_IncomeStatuses_IncomeStatusId";
        ALTER TABLE ben."Families" RENAME CONSTRAINT "FK_Beneficiaries_SocialStatuses_SocialStatusId" TO "FK_Families_SocialStatuses_SocialStatusId";
        ALTER INDEX ben."UX_Beneficiaries_Number" RENAME TO "UX_Families_Number";
        ALTER INDEX ben."IX_Beneficiaries_IncomeStatusId" RENAME TO "IX_Families_IncomeStatusId";
        ALTER INDEX ben."IX_Beneficiaries_MergedIntoId" RENAME TO "IX_Families_MergedIntoId";
        ALTER INDEX ben."IX_Beneficiaries_PriorityId" RENAME TO "IX_Families_PriorityId";
        ALTER INDEX ben."IX_Beneficiaries_SocialStatusId" RENAME TO "IX_Families_SocialStatusId";

        -- 2) the PERSON: ben."FamilyMembers" -> ben."Beneficiaries"
        ALTER TABLE ben."FamilyMembers" RENAME TO "Beneficiaries";
        ALTER TABLE ben."Beneficiaries" RENAME COLUMN "MemberNumber" TO "BeneficiaryNumber";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "PK_FamilyMembers" TO "PK_Beneficiaries";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "CK_FamilyMembers_Gender" TO "CK_Beneficiaries_Gender";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "CK_FamilyMembers_Head" TO "CK_Beneficiaries_Head";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "CK_FamilyMembers_HeadActive" TO "CK_Beneficiaries_HeadActive";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "CK_FamilyMembers_Relation" TO "CK_Beneficiaries_Relation";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "CK_FamilyMembers_RelationOther" TO "CK_Beneficiaries_RelationOther";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "CK_FamilyMembers_Status" TO "CK_Beneficiaries_Status";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "FK_FamilyMembers_Beneficiaries_FamilyId" TO "FK_Beneficiaries_Families_FamilyId";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "FK_FamilyMembers_EducationStatuses_EducationStatusId" TO "FK_Beneficiaries_EducationStatuses_EducationStatusId";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "FK_FamilyMembers_HealthStatuses_HealthStatusId" TO "FK_Beneficiaries_HealthStatuses_HealthStatusId";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "FK_FamilyMembers_WorkStatuses_WorkStatusId" TO "FK_Beneficiaries_WorkStatuses_WorkStatusId";
        ALTER INDEX ben."UX_FamilyMembers_Number" RENAME TO "UX_Beneficiaries_Number";
        ALTER INDEX ben."UX_FamilyMembers_ActiveHead" RENAME TO "UX_Beneficiaries_OneHead";
        ALTER INDEX ben."IX_FamilyMembers_FamilyId" RENAME TO "IX_Beneficiaries_FamilyId";
        ALTER INDEX ben."IX_FamilyMembers_EducationStatusId" RENAME TO "IX_Beneficiaries_EducationStatusId";
        ALTER INDEX ben."IX_FamilyMembers_HealthStatusId" RENAME TO "IX_Beneficiaries_HealthStatusId";
        ALTER INDEX ben."IX_FamilyMembers_WorkStatusId" RENAME TO "IX_Beneficiaries_WorkStatusId";

        -- identity (E1), nickname, social status (S1), waiting (R7)
        ALTER TABLE ben."Beneficiaries" ADD "IdType" smallint NOT NULL DEFAULT 1;
        ALTER TABLE ben."Beneficiaries" ADD "Nickname" character varying(100) COLLATE ar_eg_icu NULL;
        ALTER TABLE ben."Beneficiaries" ADD "SocialStatusId" uuid NULL;
        ALTER TABLE ben."Beneficiaries" ADD "IsWaiting" boolean NOT NULL DEFAULT false;
        ALTER TABLE ben."Beneficiaries" ADD "WaitingSince" date NULL;
        ALTER TABLE ben."Beneficiaries" ADD "WaitingReason" character varying(300) NULL;
        ALTER TABLE ben."Beneficiaries" ADD CONSTRAINT "CK_Beneficiaries_IdType" CHECK ("IdType" BETWEEN 1 AND 3);
        ALTER TABLE ben."Beneficiaries" ADD CONSTRAINT "CK_Beneficiaries_Waiting" CHECK (NOT "IsWaiting" OR ("Status" = 1 AND "WaitingSince" IS NOT NULL));
        DROP INDEX ben."UX_FamilyMembers_NationalId";
        CREATE UNIQUE INDEX "UX_Beneficiaries_IdNumber" ON ben."Beneficiaries" ("IdType", "NationalId") WHERE "NationalId" IS NOT NULL;
        CREATE INDEX "IX_Beneficiaries_Waiting" ON ben."Beneficiaries" ("WaitingSince") WHERE "IsWaiting";

        -- 3) the family social status -> the head (F6), kept first in a backup the Down restores from
        CREATE TABLE ben."FamilySocialStatusBackup" (
          "FamilyId" uuid PRIMARY KEY, "FamilyNumber" character varying(20) NOT NULL, "SocialStatusId" uuid NOT NULL,
          "CopiedToBeneficiaryId" uuid NULL, "Outcome" character varying(20) NOT NULL);
        INSERT INTO ben."FamilySocialStatusBackup" ("FamilyId", "FamilyNumber", "SocialStatusId", "Outcome")
        SELECT "Id", "FamilyNumber", "SocialStatusId", 'pending' FROM ben."Families";
        WITH target AS (
          SELECT DISTINCT ON (f."Id") f."Id" AS family_id, p."Id" AS person_id
          FROM ben."Families" f
          JOIN ben."Beneficiaries" p ON p."FamilyId" = f."Id" AND p."Status" = 1 AND (p."IsHead" OR p."Relation" = 1)
          ORDER BY f."Id", p."IsHead" DESC, p."CreatedAtUtc", p."BeneficiaryNumber")
        UPDATE ben."FamilySocialStatusBackup" b SET "CopiedToBeneficiaryId" = t.person_id
        FROM target t WHERE b."FamilyId" = t.family_id;
        UPDATE ben."Beneficiaries" p SET "SocialStatusId" = b."SocialStatusId"
        FROM ben."FamilySocialStatusBackup" b
        WHERE b."CopiedToBeneficiaryId" = p."Id" AND p."SocialStatusId" IS NULL;
        UPDATE ben."FamilySocialStatusBackup" b SET "Outcome" = CASE
          WHEN b."CopiedToBeneficiaryId" IS NULL THEN 'no-head'
          WHEN EXISTS (SELECT 1 FROM ben."Beneficiaries" p WHERE p."Id" = b."CopiedToBeneficiaryId" AND p."SocialStatusId" = b."SocialStatusId") THEN 'copied'
          ELSE 'conflict' END;
        ALTER TABLE ben."Families" DROP CONSTRAINT "FK_Families_SocialStatuses_SocialStatusId";
        DROP INDEX ben."IX_Families_SocialStatusId";
        ALTER TABLE ben."Families" DROP COLUMN "SocialStatusId";
        ALTER TABLE ben."Beneficiaries" ADD CONSTRAINT "FK_Beneficiaries_SocialStatuses_SocialStatusId"
          FOREIGN KEY ("SocialStatusId") REFERENCES ben."SocialStatuses" ("Id") ON DELETE RESTRICT;
        CREATE INDEX "IX_Beneficiaries_SocialStatusId" ON ben."Beneficiaries" ("SocialStatusId");

        -- 4) IsActive -> Status; IsActive becomes the generated read model of Status
        ALTER TABLE ben."Families" ADD "Status" smallint NOT NULL DEFAULT 1;
        ALTER TABLE ben."Families" ADD "StatusSince" date NULL;
        ALTER TABLE ben."Families" ADD "StatusReason" character varying(300) NULL;
        UPDATE ben."Families" SET
          "Status" = CASE WHEN "IsActive" THEN 1 ELSE 4 END,
          "StatusSince" = CASE WHEN "IsActive" THEN "RegisteredOn"
                               ELSE coalesce(("UpdatedAtUtc" AT TIME ZONE 'Africa/Cairo')::date, "RegisteredOn") END,
          "StatusReason" = CASE WHEN "IsActive" THEN NULL
                                WHEN "MergedIntoId" IS NOT NULL THEN 'دمج في أسرة أخرى'
                                ELSE 'غير نشطة قبل التحديث' END;
        ALTER TABLE ben."Families" DROP COLUMN "IsActive";
        ALTER TABLE ben."Families" ADD "IsActive" boolean GENERATED ALWAYS AS ("Status" <> 4) STORED;
        ALTER TABLE ben."Families" ADD CONSTRAINT "CK_Families_Status" CHECK ("Status" BETWEEN 1 AND 4);
        CREATE INDEX "IX_Families_Status" ON ben."Families" ("Status");

        -- 5) case types and attachments
        ALTER TABLE ben."BeneficiaryCaseTypes" RENAME TO "FamilyCaseTypes";
        ALTER TABLE ben."FamilyCaseTypes" RENAME COLUMN "BeneficiaryId" TO "FamilyId";
        ALTER TABLE ben."FamilyCaseTypes" RENAME CONSTRAINT "PK_BeneficiaryCaseTypes" TO "PK_FamilyCaseTypes";
        ALTER TABLE ben."FamilyCaseTypes" RENAME CONSTRAINT "FK_BeneficiaryCaseTypes_Beneficiaries_BeneficiaryId" TO "FK_FamilyCaseTypes_Families_FamilyId";
        ALTER TABLE ben."FamilyCaseTypes" RENAME CONSTRAINT "FK_BeneficiaryCaseTypes_CaseTypes_CaseTypeId" TO "FK_FamilyCaseTypes_CaseTypes_CaseTypeId";
        ALTER INDEX ben."IX_BeneficiaryCaseTypes_CaseTypeId" RENAME TO "IX_FamilyCaseTypes_CaseTypeId";

        ALTER TABLE ben."BeneficiaryAttachments" RENAME TO "Attachments";
        ALTER TABLE ben."Attachments" RENAME COLUMN "BeneficiaryId" TO "FamilyId";
        ALTER TABLE ben."Attachments" RENAME CONSTRAINT "PK_BeneficiaryAttachments" TO "PK_Attachments";
        ALTER TABLE ben."Attachments" RENAME CONSTRAINT "FK_BeneficiaryAttachments_Beneficiaries_BeneficiaryId" TO "FK_Attachments_Families_FamilyId";
        ALTER INDEX ben."IX_BeneficiaryAttachments_BeneficiaryId" RENAME TO "IX_Attachments_FamilyId";
        ALTER TABLE ben."Attachments" ADD "BeneficiaryId" uuid NULL;
        ALTER TABLE ben."Attachments" ADD CONSTRAINT "FK_Attachments_Beneficiaries_BeneficiaryId"
          FOREIGN KEY ("BeneficiaryId") REFERENCES ben."Beneficiaries" ("Id") ON DELETE RESTRICT;
        CREATE INDEX "IX_Attachments_BeneficiaryId" ON ben."Attachments" ("BeneficiaryId");

        ALTER TABLE ben."FamilyEvents" RENAME CONSTRAINT "FK_FamilyEvents_Beneficiaries_FamilyId" TO "FK_FamilyEvents_Families_FamilyId";

        -- 6) P3 / F9: the missing social statuses and case types, by name, fixed ids, never an update or a delete
        INSERT INTO ben."SocialStatuses" ("Id", "NameAr", "IsActive", "CreatedAtUtc")
        SELECT v.id, v.name, true, now() FROM (VALUES
          ('0f1c0001-0000-7000-8000-000000000001'::uuid, 'أعزب/عزباء'),
          ('0f1c0001-0000-7000-8000-000000000002'::uuid, 'متزوج/ة'),
          ('0f1c0001-0000-7000-8000-000000000003'::uuid, 'أرمل/ة'),
          ('0f1c0001-0000-7000-8000-000000000004'::uuid, 'مطلق/ة'),
          ('0f1c0001-0000-7000-8000-000000000005'::uuid, 'منفصل/ة')) AS v(id, name)
        WHERE NOT EXISTS (SELECT 1 FROM ben."SocialStatuses" s WHERE s."NameAr" = v.name)
        ON CONFLICT ("Id") DO NOTHING;
        INSERT INTO ben."CaseTypes" ("Id", "NameAr", "IsActive", "CreatedAtUtc")
        SELECT v.id, v.name, true, now() FROM (VALUES
          ('0f1c0002-0000-7000-8000-000000000001'::uuid, 'كفالات أسر'),
          ('0f1c0002-0000-7000-8000-000000000002'::uuid, 'كفالات أيتام'),
          ('0f1c0002-0000-7000-8000-000000000003'::uuid, 'عيني'),
          ('0f1c0002-0000-7000-8000-000000000004'::uuid, 'طبي'),
          ('0f1c0002-0000-7000-8000-000000000005'::uuid, 'تجهيز عرائس'),
          ('0f1c0002-0000-7000-8000-000000000006'::uuid, 'مشاريع'),
          ('0f1c0002-0000-7000-8000-000000000007'::uuid, 'غارمين')) AS v(id, name)
        WHERE NOT EXISTS (SELECT 1 FROM ben."CaseTypes" c WHERE c."NameAr" = v.name)
        ON CONFLICT ("Id") DO NOTHING;
        """);

    /// <inheritdoc />
    /// <remarks>Reverses ONLY this migration's own changes. The seeded lookups stay (they may already be in use - BR-007).
    /// The new person columns (ID type, nickname, social status, waiting) are dropped with their values; the family social
    /// status comes back exactly from the backup; <c>IsActive</c> comes back from <c>Status</c> (Waiting and Suspended were
    /// "active").</remarks>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
        ALTER TABLE ben."FamilyEvents" RENAME CONSTRAINT "FK_FamilyEvents_Families_FamilyId" TO "FK_FamilyEvents_Beneficiaries_FamilyId";

        DROP INDEX ben."IX_Attachments_BeneficiaryId";
        ALTER TABLE ben."Attachments" DROP CONSTRAINT "FK_Attachments_Beneficiaries_BeneficiaryId";
        ALTER TABLE ben."Attachments" DROP COLUMN "BeneficiaryId";
        ALTER INDEX ben."IX_Attachments_FamilyId" RENAME TO "IX_BeneficiaryAttachments_BeneficiaryId";
        ALTER TABLE ben."Attachments" RENAME CONSTRAINT "FK_Attachments_Families_FamilyId" TO "FK_BeneficiaryAttachments_Beneficiaries_BeneficiaryId";
        ALTER TABLE ben."Attachments" RENAME CONSTRAINT "PK_Attachments" TO "PK_BeneficiaryAttachments";
        ALTER TABLE ben."Attachments" RENAME COLUMN "FamilyId" TO "BeneficiaryId";
        ALTER TABLE ben."Attachments" RENAME TO "BeneficiaryAttachments";

        ALTER INDEX ben."IX_FamilyCaseTypes_CaseTypeId" RENAME TO "IX_BeneficiaryCaseTypes_CaseTypeId";
        ALTER TABLE ben."FamilyCaseTypes" RENAME CONSTRAINT "FK_FamilyCaseTypes_CaseTypes_CaseTypeId" TO "FK_BeneficiaryCaseTypes_CaseTypes_CaseTypeId";
        ALTER TABLE ben."FamilyCaseTypes" RENAME CONSTRAINT "FK_FamilyCaseTypes_Families_FamilyId" TO "FK_BeneficiaryCaseTypes_Beneficiaries_BeneficiaryId";
        ALTER TABLE ben."FamilyCaseTypes" RENAME CONSTRAINT "PK_FamilyCaseTypes" TO "PK_BeneficiaryCaseTypes";
        ALTER TABLE ben."FamilyCaseTypes" RENAME COLUMN "FamilyId" TO "BeneficiaryId";
        ALTER TABLE ben."FamilyCaseTypes" RENAME TO "BeneficiaryCaseTypes";

        -- Status -> IsActive (a plain column again)
        DROP INDEX ben."IX_Families_Status";
        ALTER TABLE ben."Families" DROP CONSTRAINT "CK_Families_Status";
        ALTER TABLE ben."Families" DROP COLUMN "IsActive";
        ALTER TABLE ben."Families" ADD "IsActive" boolean NOT NULL DEFAULT true;
        UPDATE ben."Families" SET "IsActive" = ("Status" <> 4);
        ALTER TABLE ben."Families" ALTER COLUMN "IsActive" DROP DEFAULT;
        ALTER TABLE ben."Families" DROP COLUMN "StatusReason";
        ALTER TABLE ben."Families" DROP COLUMN "StatusSince";
        ALTER TABLE ben."Families" DROP COLUMN "Status";

        -- the family social status, exactly as it was (from the backup)
        DROP INDEX ben."IX_Beneficiaries_SocialStatusId";
        ALTER TABLE ben."Beneficiaries" DROP CONSTRAINT "FK_Beneficiaries_SocialStatuses_SocialStatusId";
        ALTER TABLE ben."Families" ADD "SocialStatusId" uuid NULL;
        UPDATE ben."Families" f SET "SocialStatusId" = b."SocialStatusId" FROM ben."FamilySocialStatusBackup" b WHERE b."FamilyId" = f."Id";
        UPDATE ben."Families" f SET "SocialStatusId" = coalesce(
            (SELECT p."SocialStatusId" FROM ben."Beneficiaries" p WHERE p."FamilyId" = f."Id" AND p."IsHead" AND p."SocialStatusId" IS NOT NULL LIMIT 1),
            (SELECT s."Id" FROM ben."SocialStatuses" s ORDER BY s."CreatedAtUtc", s."Id" LIMIT 1))
          WHERE f."SocialStatusId" IS NULL;
        ALTER TABLE ben."Families" ALTER COLUMN "SocialStatusId" SET NOT NULL;
        ALTER TABLE ben."Families" ADD CONSTRAINT "FK_Families_SocialStatuses_SocialStatusId"
          FOREIGN KEY ("SocialStatusId") REFERENCES ben."SocialStatuses" ("Id") ON DELETE RESTRICT;
        CREATE INDEX "IX_Families_SocialStatusId" ON ben."Families" ("SocialStatusId");
        DROP TABLE ben."FamilySocialStatusBackup";

        -- the person columns this migration added
        DROP INDEX ben."IX_Beneficiaries_Waiting";
        DROP INDEX ben."UX_Beneficiaries_IdNumber";
        CREATE UNIQUE INDEX "UX_FamilyMembers_NationalId" ON ben."Beneficiaries" ("NationalId") WHERE "NationalId" IS NOT NULL;
        ALTER TABLE ben."Beneficiaries" DROP CONSTRAINT "CK_Beneficiaries_Waiting";
        ALTER TABLE ben."Beneficiaries" DROP CONSTRAINT "CK_Beneficiaries_IdType";
        ALTER TABLE ben."Beneficiaries" DROP COLUMN "WaitingReason";
        ALTER TABLE ben."Beneficiaries" DROP COLUMN "WaitingSince";
        ALTER TABLE ben."Beneficiaries" DROP COLUMN "IsWaiting";
        ALTER TABLE ben."Beneficiaries" DROP COLUMN "SocialStatusId";
        ALTER TABLE ben."Beneficiaries" DROP COLUMN "Nickname";
        ALTER TABLE ben."Beneficiaries" DROP COLUMN "IdType";

        -- the person back to ben."FamilyMembers"
        ALTER INDEX ben."IX_Beneficiaries_WorkStatusId" RENAME TO "IX_FamilyMembers_WorkStatusId";
        ALTER INDEX ben."IX_Beneficiaries_HealthStatusId" RENAME TO "IX_FamilyMembers_HealthStatusId";
        ALTER INDEX ben."IX_Beneficiaries_EducationStatusId" RENAME TO "IX_FamilyMembers_EducationStatusId";
        ALTER INDEX ben."IX_Beneficiaries_FamilyId" RENAME TO "IX_FamilyMembers_FamilyId";
        ALTER INDEX ben."UX_Beneficiaries_OneHead" RENAME TO "UX_FamilyMembers_ActiveHead";
        ALTER INDEX ben."UX_Beneficiaries_Number" RENAME TO "UX_FamilyMembers_Number";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "FK_Beneficiaries_WorkStatuses_WorkStatusId" TO "FK_FamilyMembers_WorkStatuses_WorkStatusId";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "FK_Beneficiaries_HealthStatuses_HealthStatusId" TO "FK_FamilyMembers_HealthStatuses_HealthStatusId";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "FK_Beneficiaries_EducationStatuses_EducationStatusId" TO "FK_FamilyMembers_EducationStatuses_EducationStatusId";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "FK_Beneficiaries_Families_FamilyId" TO "FK_FamilyMembers_Beneficiaries_FamilyId";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "CK_Beneficiaries_Status" TO "CK_FamilyMembers_Status";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "CK_Beneficiaries_RelationOther" TO "CK_FamilyMembers_RelationOther";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "CK_Beneficiaries_Relation" TO "CK_FamilyMembers_Relation";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "CK_Beneficiaries_HeadActive" TO "CK_FamilyMembers_HeadActive";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "CK_Beneficiaries_Head" TO "CK_FamilyMembers_Head";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "CK_Beneficiaries_Gender" TO "CK_FamilyMembers_Gender";
        ALTER TABLE ben."Beneficiaries" RENAME CONSTRAINT "PK_Beneficiaries" TO "PK_FamilyMembers";
        ALTER TABLE ben."Beneficiaries" RENAME COLUMN "BeneficiaryNumber" TO "MemberNumber";
        ALTER TABLE ben."Beneficiaries" RENAME TO "FamilyMembers";

        -- the family back to ben."Beneficiaries"
        ALTER INDEX ben."IX_Families_SocialStatusId" RENAME TO "IX_Beneficiaries_SocialStatusId";
        ALTER INDEX ben."IX_Families_PriorityId" RENAME TO "IX_Beneficiaries_PriorityId";
        ALTER INDEX ben."IX_Families_MergedIntoId" RENAME TO "IX_Beneficiaries_MergedIntoId";
        ALTER INDEX ben."IX_Families_IncomeStatusId" RENAME TO "IX_Beneficiaries_IncomeStatusId";
        ALTER INDEX ben."UX_Families_Number" RENAME TO "UX_Beneficiaries_Number";
        ALTER TABLE ben."Families" RENAME CONSTRAINT "FK_Families_SocialStatuses_SocialStatusId" TO "FK_Beneficiaries_SocialStatuses_SocialStatusId";
        ALTER TABLE ben."Families" RENAME CONSTRAINT "FK_Families_IncomeStatuses_IncomeStatusId" TO "FK_Beneficiaries_IncomeStatuses_IncomeStatusId";
        ALTER TABLE ben."Families" RENAME CONSTRAINT "FK_Families_BeneficiaryPriorities_PriorityId" TO "FK_Beneficiaries_BeneficiaryPriorities_PriorityId";
        ALTER TABLE ben."Families" RENAME CONSTRAINT "FK_Families_Families_MergedIntoId" TO "FK_Beneficiaries_Beneficiaries_MergedIntoId";
        ALTER TABLE ben."Families" RENAME CONSTRAINT "CK_Families_MonthlyIncome" TO "CK_Beneficiaries_MonthlyIncome";
        ALTER TABLE ben."Families" RENAME CONSTRAINT "PK_Families" TO "PK_Beneficiaries";
        ALTER TABLE ben."Families" RENAME COLUMN "DeclaredHouseholdSize" TO "HouseholdSize";
        ALTER TABLE ben."Families" RENAME COLUMN "NameAr" TO "FullNameAr";
        ALTER TABLE ben."Families" RENAME COLUMN "FamilyNumber" TO "BeneficiaryNumber";
        ALTER TABLE ben."Families" RENAME TO "Beneficiaries";
        """);
}
