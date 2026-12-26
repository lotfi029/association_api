using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261226145218_LoanWriteOffs : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "LoanWriteOffs",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                LoanId = table.Column<Guid>(type: "uuid", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Date = table.Column<DateOnly>(type: "date", nullable: false),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                AttachmentPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                AttachmentFileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                AttachmentContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                WrittenOffBy = table.Column<Guid>(type: "uuid", nullable: false),
                WrittenOffAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                SourceEntryId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LoanWriteOffs", x => x.Id);
                table.CheckConstraint("CK_LoanWriteOffs_Amount", "\"Amount\" > 0");
                table.CheckConstraint("CK_LoanWriteOffs_File", "num_nonnulls(\"AttachmentPath\", \"AttachmentFileName\", \"AttachmentContentType\") IN (0, 3)");
                table.ForeignKey(
                    name: "FK_LoanWriteOffs_Loans_LoanId",
                    column: x => x.LoanId,
                    principalSchema: "fin",
                    principalTable: "Loans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LoanWriteOffs_SimpleEntries_SourceEntryId",
                    column: x => x.SourceEntryId,
                    principalSchema: "fin",
                    principalTable: "SimpleEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LoanWriteOffReversals",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                WriteOffId = table.Column<Guid>(type: "uuid", nullable: false),
                Date = table.Column<DateOnly>(type: "date", nullable: false),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                ReversedBy = table.Column<Guid>(type: "uuid", nullable: false),
                ReversedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LoanWriteOffReversals", x => x.Id);
                table.ForeignKey(
                    name: "FK_LoanWriteOffReversals_LoanWriteOffs_WriteOffId",
                    column: x => x.WriteOffId,
                    principalSchema: "fin",
                    principalTable: "LoanWriteOffs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "UX_LoanWriteOffReversals_WriteOffId",
            schema: "fin",
            table: "LoanWriteOffReversals",
            column: "WriteOffId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LoanWriteOffs_LoanId",
            schema: "fin",
            table: "LoanWriteOffs",
            column: "LoanId");

        migrationBuilder.CreateIndex(
            name: "UX_LoanWriteOffs_SourceEntryId",
            schema: "fin",
            table: "LoanWriteOffs",
            column: "SourceEntryId",
            unique: true,
            filter: "\"SourceEntryId\" IS NOT NULL");

        // What was written off and taken back is history - insert-only (row + TRUNCATE trigger, REVOKE).
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION fin.loan_write_offs_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION '% is insert-only (association_docs#140)', TG_TABLE_NAME;
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_loan_write_offs_immutable
            BEFORE UPDATE OR DELETE ON fin."LoanWriteOffs"
            FOR EACH ROW EXECUTE FUNCTION fin.loan_write_offs_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_loan_write_offs_no_truncate
            BEFORE TRUNCATE ON fin."LoanWriteOffs"
            FOR EACH STATEMENT EXECUTE FUNCTION fin.loan_write_offs_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_loan_write_off_reversals_immutable
            BEFORE UPDATE OR DELETE ON fin."LoanWriteOffReversals"
            FOR EACH ROW EXECUTE FUNCTION fin.loan_write_offs_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_loan_write_off_reversals_no_truncate
            BEFORE TRUNCATE ON fin."LoanWriteOffReversals"
            FOR EACH STATEMENT EXECUTE FUNCTION fin.loan_write_offs_immutable();
            """);
        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON fin.\"LoanWriteOffs\" FROM PUBLIC;");
        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON fin.\"LoanWriteOffReversals\" FROM PUBLIC;");

        // At most one live write-off for a loan. "Live" is "has no reversal row", which a unique index can't say; the loan's row
        // lock makes two inserts for one loan wait for each other (the app holds it already).
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION fin.loan_write_offs_one_live() RETURNS trigger AS $$
            BEGIN
                PERFORM 1 FROM fin."Loans" WHERE "Id" = NEW."LoanId" FOR UPDATE;
                IF EXISTS (
                    SELECT 1 FROM fin."LoanWriteOffs" w
                    WHERE w."LoanId" = NEW."LoanId"
                      AND NOT EXISTS (SELECT 1 FROM fin."LoanWriteOffReversals" r WHERE r."WriteOffId" = w."Id")) THEN
                    RAISE EXCEPTION 'loan % already has a live write-off', NEW."LoanId" USING ERRCODE = 'unique_violation';
                END IF;
                RETURN NEW;
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_loan_write_offs_one_live
            BEFORE INSERT ON fin."LoanWriteOffs"
            FOR EACH ROW EXECUTE FUNCTION fin.loan_write_offs_one_live();
            """);

        // The write-offs made as simple entries (template 5 «إعفاء» on a loan; Approved 3 or Reversed 6) and their reversals, copied in
        // the order they were posted: a loan written off twice was given back in between. Only what is missing is copied, so it can
        // run any number of times. It is a function because it also runs at every start (LoanWriteOffCopy): the old API still serves
        // while this migration runs, and after a rollback, and may post one more. What can't be copied is named in a WARNING and
        // left alone; fin_loan_check.sql then shows its loan.
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION fin.copy_loan_write_offs() RETURNS integer AS $$
            DECLARE
                e record;
                record_id uuid;
                copied integer := 0;
                left_out text[] := ARRAY[]::text[];
            BEGIN
                FOR e IN
                    SELECT o."Number" AS entry_number, o."Id" AS entry_id, o."LoanId" AS loan_id, o."Amount" AS amount, o."Date" AS written_on,
                           o."Status" = 6 AS is_reversed,
                           COALESCE(NULLIF(btrim(o."Reason"), ''), o."Description") AS reason,
                           o."AttachmentPath" AS file_path,
                           CASE WHEN o."AttachmentPath" IS NOT NULL THEN COALESCE(o."AttachmentFileName", 'attachment') END AS file_name,
                           CASE WHEN o."AttachmentPath" IS NOT NULL THEN COALESCE(o."AttachmentContentType", 'application/octet-stream') END AS file_type,
                           COALESCE(o."ApprovedBy", o."SubmittedBy", o."CreatedBy") AS written_by,
                           COALESCE(o."ApprovedAtUtc", o."SubmittedAtUtc", o."CreatedAtUtc") AS written_at,
                           w."Id" AS known_id,
                           m."Date" AS reversed_on,
                           COALESCE(NULLIF(btrim(m."Reason"), ''), m."Description") AS reversal_reason,
                           COALESCE(m."ApprovedBy", m."SubmittedBy", m."CreatedBy") AS reversed_by,
                           COALESCE(m."ApprovedAtUtc", m."SubmittedAtUtc", m."CreatedAtUtc") AS reversed_at
                    FROM fin."SimpleEntries" o
                    LEFT JOIN fin."SimpleEntries" m ON m."Id" = o."ReversedByEntryId"
                    LEFT JOIN fin."LoanWriteOffs" w ON w."SourceEntryId" = o."Id"
                    WHERE o."Template" = 5 AND o."LoanId" IS NOT NULL AND o."ReversalOfId" IS NULL AND o."Status" IN (3, 6)
                      AND (w."Id" IS NULL
                        OR (o."Status" = 6 AND NOT EXISTS (SELECT 1 FROM fin."LoanWriteOffReversals" r WHERE r."WriteOffId" = w."Id")))
                    ORDER BY COALESCE(o."ApprovedAtUtc", o."SubmittedAtUtc", o."CreatedAtUtc"), o."Number"
                LOOP
                    IF e.written_by IS NULL OR (e.is_reversed AND e.reversed_by IS NULL)
                        OR (e.known_id IS NULL AND EXISTS (
                            SELECT 1 FROM fin."LoanWriteOffs" w
                            WHERE w."LoanId" = e.loan_id
                              AND NOT EXISTS (SELECT 1 FROM fin."LoanWriteOffReversals" r WHERE r."WriteOffId" = w."Id"))) THEN
                        left_out := array_append(left_out, e.entry_number::text);
                        CONTINUE;
                    END IF;

                    record_id := e.known_id;
                    IF record_id IS NULL THEN
                        record_id := gen_random_uuid();
                        INSERT INTO fin."LoanWriteOffs" ("Id", "LoanId", "Amount", "Date", "Reason", "AttachmentPath", "AttachmentFileName",
                            "AttachmentContentType", "WrittenOffBy", "WrittenOffAtUtc", "SourceEntryId")
                        VALUES (record_id, e.loan_id, e.amount, e.written_on, e.reason, e.file_path, e.file_name, e.file_type,
                            e.written_by, e.written_at, e.entry_id);
                        copied := copied + 1;
                    END IF;

                    IF e.is_reversed THEN
                        INSERT INTO fin."LoanWriteOffReversals" ("Id", "WriteOffId", "Date", "Reason", "ReversedBy", "ReversedAtUtc")
                        VALUES (gen_random_uuid(), record_id, e.reversed_on, e.reversal_reason, e.reversed_by, e.reversed_at);
                        copied := copied + 1;
                    END IF;
                END LOOP;

                IF cardinality(left_out) > 0 THEN
                    RAISE WARNING 'loan write-offs: % simple entries could not be copied: %', cardinality(left_out), array_to_string(left_out, ', ');
                END IF;
                RETURN copied;
            END;
            $$ LANGUAGE plpgsql;
            """);
        // A DO block of its own: the idempotent script puts every statement inside a plpgsql block, where a bare SELECT is refused.
        migrationBuilder.Sql("DO $$ BEGIN PERFORM fin.copy_loan_write_offs(); END; $$;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "LoanWriteOffReversals",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "LoanWriteOffs",
            schema: "fin");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS fin.copy_loan_write_offs();");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS fin.loan_write_offs_one_live();");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS fin.loan_write_offs_immutable();");
    }
}
