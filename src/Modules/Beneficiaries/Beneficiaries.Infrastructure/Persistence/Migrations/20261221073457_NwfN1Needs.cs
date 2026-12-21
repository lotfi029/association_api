using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <summary>NWF N1 (03-schema "Migration", D14, D26-D29): one need = one item; money lines lose their need link. Not EF's
/// generated alter (owner review of the N1 plan): hand-ordered so every check and record runs while the old rows still
/// exist, and nothing points at a dropped row.
/// <list type="number">
/// <item>Q7 guard: income lines that differ only by their old need line would collide on the rebuilt
/// <c>UX_FamilyIncomes_Line</c> - stop with the count before anything changes (the owner merges them by hand).</item>
/// <item>One <c>shared.audit_logs</c> row per family that had needs, so its history says the old needs were removed.</item>
/// <item><c>LegacySensitiveIds</c>: the ids of the old medical rows (needs, lines, documents, attachments, the money lines and
/// SPN needs tied to a medical line or to a line no longer found) - their audit rows and notes stay hidden without
/// Members.Health once the links are gone.</item>
/// <item><c>spn.Needs.NeedLineId</c> cleared (Q2).</item>
/// <item>Money lines: <c>NeedLineId</c> dropped (D26), the expense <c>Status</c> / <c>StatusDate</c> added (D28),
/// <c>UX_FamilyExpenses_Line</c> dropped (D29), <c>UX_FamilyIncomes_Line</c> rebuilt without the need.</item>
/// <item>The old need documents and their attachment rows deleted (D13/D14; the files stay on disk), <c>NeedLines</c> and
/// <c>Needs</c> dropped.</item>
/// <item>The new <c>Needs</c>, with its expense source (D27).</item>
/// <item>The family figures reset (Q3), <c>ben.need_number_seq</c> restarted, the documents' foreign key re-pointed (CASCADE).</item>
/// </list>
/// The Inventory migration (runs first) already kept the lendings' health flag and cleared their need lines.</summary>
public partial class _20261221073457_NwfN1Needs : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(IncomeClashGuard);
        migrationBuilder.Sql(AuditRows);
        migrationBuilder.CreateTable(
            name: "LegacySensitiveIds",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_LegacySensitiveIds", x => x.Id));
        migrationBuilder.Sql(LegacyIds);
        migrationBuilder.Sql(LegacyIdsInsertOnly);
        migrationBuilder.Sql(SponsorshipAndMoneyLines);
        migrationBuilder.Sql(RemoveOldNeeds);
        migrationBuilder.Sql(CreateNeeds);
        migrationBuilder.Sql(FamiliesAndKeys);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DO $nwf$ BEGIN RAISE EXCEPTION 'NWF N1 cannot be undone: the old needs and lines were removed (restore the pg_dump).'; END $nwf$;");

    // Step 1 (Q7). Expenses need no guard: D29 drops their uniqueness.
    private const string IncomeClashGuard = """
        DO $nwf$
        DECLARE clashes int;
        BEGIN
            SELECT count(*) INTO clashes
            FROM (SELECT 1 FROM ben."FamilyIncomes" GROUP BY "FamilyId", "BeneficiaryId", "IncomeTypeId" HAVING count(*) > 1) i;
            IF clashes > 0 THEN
                RAISE EXCEPTION 'NWF N1: % income group(s) differ only by need line; merge them by hand before this migration.', clashes;
            END IF;
        END
        $nwf$;
        """;

    // Step 2. The row names no count and no category, so it says nothing about a hidden (medical) need.
    private const string AuditRows = """
        INSERT INTO shared.audit_logs (id, action, entity_name, entity_id, new_values, changed_columns, module, "timestamp", request_path)
        SELECT gen_random_uuid(), 2, 'Family', f."FamilyId"::text,
               jsonb_build_object('Needs', 'تغيّر نظام الاحتياجات: حُذفت الاحتياجات القديمة وبنودها ومستنداتها.'),
               '["Needs"]'::jsonb, 'ben', now(), 'migration:NwfN1Needs'
        FROM (SELECT DISTINCT "FamilyId" FROM ben."Needs") f;
        """;

    // Step 3.
    private const string LegacyIds = """
        WITH sn AS (
            SELECT n."Id" FROM ben."Needs" n JOIN ben."NeedCategories" c ON c."Id" = n."CategoryId" WHERE c."IsSensitive"),
        sl AS (SELECT l."Id" FROM ben."NeedLines" l WHERE l."NeedId" IN (SELECT "Id" FROM sn)),
        sd AS (SELECT d."Id", d."AttachmentId" FROM ben."NeedDocuments" d WHERE d."NeedId" IN (SELECT "Id" FROM sn))
        INSERT INTO ben."LegacySensitiveIds" ("Id")
        SELECT "Id" FROM sn
        UNION SELECT "Id" FROM sl
        UNION SELECT "Id" FROM sd
        UNION SELECT "AttachmentId" FROM sd
        UNION SELECT i."Id" FROM ben."FamilyIncomes" i WHERE i."NeedLineId" IN (SELECT "Id" FROM sl)
        UNION SELECT e."Id" FROM ben."FamilyExpenses" e WHERE e."NeedLineId" IN (SELECT "Id" FROM sl)
        UNION SELECT s."Id" FROM spn."Needs" s
              WHERE s."NeedLineId" IN (SELECT "Id" FROM sl)
                 OR (s."NeedLineId" IS NOT NULL AND NOT EXISTS (SELECT 1 FROM ben."NeedLines" l WHERE l."Id" = s."NeedLineId"));
        """;

    // The recorded ids are kept for good (03): insert-only, the same guard as spn."Events"; 99-grants.sql mirrors the REVOKE.
    private const string LegacyIdsInsertOnly = """
        CREATE OR REPLACE FUNCTION ben.legacy_sensitive_ids_immutable() RETURNS trigger LANGUAGE plpgsql AS $fn$
        BEGIN
            RAISE EXCEPTION 'ben.LegacySensitiveIds is insert-only';
        END;
        $fn$;
        CREATE TRIGGER trg_ben_legacy_sensitive_ids_immutable BEFORE UPDATE OR DELETE ON ben."LegacySensitiveIds"
            FOR EACH ROW EXECUTE FUNCTION ben.legacy_sensitive_ids_immutable();
        CREATE TRIGGER trg_ben_legacy_sensitive_ids_no_truncate BEFORE TRUNCATE ON ben."LegacySensitiveIds"
            FOR EACH STATEMENT EXECUTE FUNCTION ben.legacy_sensitive_ids_immutable();
        REVOKE UPDATE, DELETE ON ben."LegacySensitiveIds" FROM PUBLIC;
        """;

    // Steps 4-5.
    private const string SponsorshipAndMoneyLines = """
        UPDATE spn."Needs" SET "NeedLineId" = NULL WHERE "NeedLineId" IS NOT NULL;

        ALTER TABLE ben."FamilyIncomes" DROP CONSTRAINT "FK_FamilyIncomes_NeedLines_NeedLineId";
        ALTER TABLE ben."FamilyExpenses" DROP CONSTRAINT "FK_FamilyExpenses_NeedLines_NeedLineId";
        DROP INDEX ben."UX_FamilyIncomes_Line";
        DROP INDEX ben."UX_FamilyExpenses_Line";
        DROP INDEX ben."IX_FamilyIncomes_NeedLineId";
        DROP INDEX ben."IX_FamilyExpenses_NeedLineId";
        ALTER TABLE ben."FamilyIncomes" DROP COLUMN "NeedLineId";
        ALTER TABLE ben."FamilyExpenses" DROP COLUMN "NeedLineId";
        CREATE UNIQUE INDEX "UX_FamilyIncomes_Line" ON ben."FamilyIncomes" ("FamilyId", "BeneficiaryId", "IncomeTypeId") NULLS NOT DISTINCT;

        ALTER TABLE ben."FamilyExpenses" ADD "Status" smallint NOT NULL DEFAULT 1;
        ALTER TABLE ben."FamilyExpenses" ADD "StatusDate" date;
        ALTER TABLE ben."FamilyExpenses" ADD CONSTRAINT "CK_FamilyExpenses_Status" CHECK ("Status" IN (1, 2));
        CREATE INDEX "IX_FamilyExpenses_Family" ON ben."FamilyExpenses" ("FamilyId");
        """;

    // Step 6. A temp table keeps the attachment ids while their documents are deleted first.
    private const string RemoveOldNeeds = """
        ALTER TABLE ben."NeedDocuments" DROP CONSTRAINT "FK_NeedDocuments_NeedLines_NeedLineId";
        ALTER TABLE ben."NeedDocuments" DROP CONSTRAINT "FK_NeedDocuments_Needs_NeedId";
        ALTER TABLE ben."NeedLines" DROP CONSTRAINT "FK_NeedLines_Needs_NeedId";

        CREATE TEMP TABLE nwf_need_attachments ON COMMIT DROP AS SELECT "AttachmentId" AS "Id" FROM ben."NeedDocuments";
        DELETE FROM ben."NeedDocuments";
        DELETE FROM ben."Attachments" WHERE "Id" IN (SELECT "Id" FROM nwf_need_attachments);
        DROP INDEX ben."IX_NeedDocuments_NeedLineId";
        ALTER TABLE ben."NeedDocuments" DROP COLUMN "NeedLineId";

        DROP TABLE ben."NeedLines";
        DROP TABLE ben."Needs";
        """;

    // Step 7: the new table, as the model scripts it (dotnet ef dbcontext script).
    private const string CreateNeeds = """
        CREATE TABLE ben."Needs" (
            "Id" uuid NOT NULL,
            "Number" character varying(20) NOT NULL,
            "FamilyId" uuid NOT NULL,
            "BeneficiaryId" uuid,
            "CategoryId" uuid NOT NULL,
            "Kind" smallint NOT NULL,
            "ItemId" uuid,
            "Quantity" numeric(18,3),
            "Amount" numeric(12,2),
            "WarehouseId" uuid,
            "ReceiverName" character varying(150) COLLATE ar_eg_icu,
            "ReceiverNationalId" character varying(20),
            "ReceiverPhone" character varying(30),
            "PeriodType" smallint,
            "AccountId" uuid,
            "FundId" uuid,
            "ExpenseCategoryId" uuid,
            "Description" character varying(300) COLLATE ar_eg_icu,
            "Priority" smallint NOT NULL DEFAULT 2,
            "NeededBy" date,
            "Status" smallint NOT NULL DEFAULT 1,
            "StatusDate" date NOT NULL,
            "StatusReason" character varying(300),
            "CompletedByDocType" character varying(20),
            "CompletedByDocId" uuid,
            "CompletedByDocNumber" character varying(30),
            "Notes" character varying(1000),
            "CreatedByEmployeeId" uuid NOT NULL,
            "SourceExpenseLineId" uuid,
            "CompletesSourceExpense" boolean NOT NULL DEFAULT FALSE,
            "IsActive" boolean NOT NULL,
            "CreatedAtUtc" timestamp with time zone NOT NULL,
            "UpdatedAtUtc" timestamp with time zone,
            CONSTRAINT "PK_Needs" PRIMARY KEY ("Id"),
            CONSTRAINT "CK_Needs_Amount" CHECK ("Amount" IS NULL OR "Amount" > 0),
            CONSTRAINT "CK_Needs_Completed" CHECK (("Status" IN (2, 4, 5)) = ("CompletedByDocId" IS NOT NULL)),
            CONSTRAINT "CK_Needs_Kind" CHECK ("Kind" BETWEEN 1 AND 3),
            CONSTRAINT "CK_Needs_Kind_Shape" CHECK (("Kind" IN (1, 2) AND "ItemId" IS NOT NULL AND "Quantity" IS NOT NULL AND "Amount" IS NULL AND "AccountId" IS NULL AND "FundId" IS NULL AND "ExpenseCategoryId" IS NULL) OR ("Kind" = 3 AND "Amount" IS NOT NULL AND "ItemId" IS NULL AND "Quantity" IS NULL AND "WarehouseId" IS NULL AND "ReceiverName" IS NULL AND "ReceiverNationalId" IS NULL AND "ReceiverPhone" IS NULL AND "PeriodType" IS NULL)),
            CONSTRAINT "CK_Needs_Kind_Status" CHECK (("Status" <> 5 OR "Kind" = 2) AND ("Status" <> 4 OR "Kind" IN (1, 3))),
            CONSTRAINT "CK_Needs_PeriodType" CHECK ("PeriodType" IS NULL OR "PeriodType" IN (1, 2)),
            CONSTRAINT "CK_Needs_Priority" CHECK ("Priority" IN (1, 2)),
            CONSTRAINT "CK_Needs_Quantity" CHECK ("Quantity" IS NULL OR "Quantity" > 0),
            CONSTRAINT "CK_Needs_Status" CHECK ("Status" BETWEEN 1 AND 5),
            CONSTRAINT "FK_Needs_Beneficiaries_BeneficiaryId" FOREIGN KEY ("BeneficiaryId") REFERENCES ben."Beneficiaries" ("Id") ON DELETE RESTRICT,
            CONSTRAINT "FK_Needs_Families_FamilyId" FOREIGN KEY ("FamilyId") REFERENCES ben."Families" ("Id") ON DELETE RESTRICT,
            CONSTRAINT "FK_Needs_FamilyExpenses_SourceExpenseLineId" FOREIGN KEY ("SourceExpenseLineId") REFERENCES ben."FamilyExpenses" ("Id") ON DELETE SET NULL,
            CONSTRAINT "FK_Needs_NeedCategories_CategoryId" FOREIGN KEY ("CategoryId") REFERENCES ben."NeedCategories" ("Id") ON DELETE RESTRICT
        );

        CREATE INDEX "IX_Needs_BeneficiaryId" ON ben."Needs" ("BeneficiaryId");
        CREATE INDEX "IX_Needs_Board" ON ben."Needs" ("Status", "Priority", "CreatedAtUtc", "Id");
        CREATE INDEX "IX_Needs_CategoryId" ON ben."Needs" ("CategoryId");
        CREATE INDEX "IX_Needs_Family_Status" ON ben."Needs" ("FamilyId", "Status");
        CREATE INDEX "IX_Needs_Item_Open" ON ben."Needs" ("ItemId") WHERE "Status" = 1;
        CREATE UNIQUE INDEX "UX_Needs_Number" ON ben."Needs" ("Number");
        CREATE UNIQUE INDEX "UX_Needs_SourceExpense_Open" ON ben."Needs" ("SourceExpenseLineId")
            WHERE "Status" = 1 AND "SourceExpenseLineId" IS NOT NULL;
        """;

    // Step 8.
    private const string FamiliesAndKeys = """
        ALTER TABLE ben."Families" DROP COLUMN "WaitingLinesCount";
        ALTER TABLE ben."Families" DROP COLUMN "OpenNeedsMonthlyCost";
        ALTER TABLE ben."Families" RENAME COLUMN "OpenNeedsOneTimeCost" TO "OpenFinanceAmount";
        UPDATE ben."Families" SET "TotalNeedsCount" = 0, "OpenNeedsCount" = 0, "OpenFinanceAmount" = 0
        WHERE "TotalNeedsCount" <> 0 OR "OpenNeedsCount" <> 0 OR "OpenFinanceAmount" <> 0;

        ALTER SEQUENCE ben.need_number_seq RESTART WITH 1;

        ALTER TABLE ben."NeedDocuments" ADD CONSTRAINT "FK_NeedDocuments_Needs_NeedId"
            FOREIGN KEY ("NeedId") REFERENCES ben."Needs" ("Id") ON DELETE CASCADE;
        """;
}
