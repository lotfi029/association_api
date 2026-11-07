using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class INV2_S5_MigrateDocuments : Migration
{
    /// <summary>INV2-S5 Up = scripts/inv2/s5-up.sql (copied verbatim; never edit one without the other).</summary>
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        """"
        -- INV2-S5 Up (plan §3 S5, owner A6): the old Inventory documents become StockEntries / StockCounts with the SAME ids and
        -- numbers. The only ledger write is SourceDocumentType, with the immutability row trigger disabled for that one statement
        -- and enabled again in the same transaction. inv."Stock" is never written. The 15 old tables move to inv_legacy (D9).
        -- This file is the body of migration INV2_S5_MigrateDocuments (Up); it is run inside the migration's transaction.
        -- Review S5 (M-1..M-8) corrections are marked inline.

        -- Timestamps the old tables never stored: a document was submitted when its first original ledger row was written, and
        -- cancelled when its first reversal was written. A document with no original ledger row was never posted.
        CREATE TEMP TABLE inv2_doc_times ON COMMIT DROP AS
        SELECT "SourceDocumentType" AS doc_type, "SourceDocumentId" AS doc_id,
               min("TransactionDate") FILTER (WHERE "ReversalOfTransactionId" IS NULL) AS submitted_at,
               min("TransactionDate") FILTER (WHERE "ReversalOfTransactionId" IS NOT NULL) AS cancelled_at
        FROM inv."StockTransactions"
        WHERE "SourceDocumentType" IN ('StockReceipt', 'Distribution', 'StockReturn', 'StockTransfer', 'StockAdjustment', 'KitchenIssue', 'KitchenReturnReceipt')
        GROUP BY 1, 2;

        -- M-1: the supplier type. On an existing database the suppliers live in sup; on a fresh one this migration runs before the
        -- Suppliers context moves them out of inv (and the receipt table is empty anyway). Dynamic SQL, so neither name is resolved
        -- unless it exists.
        CREATE TEMP TABLE inv2_supplier_type ("Id" uuid PRIMARY KEY, "SupplierType" int NOT NULL) ON COMMIT DROP;
        DO $$
        BEGIN
            IF to_regclass('sup."Suppliers"') IS NOT NULL THEN
                EXECUTE 'INSERT INTO inv2_supplier_type SELECT "Id", "SupplierType" FROM sup."Suppliers"';
            ELSIF to_regclass('inv."Suppliers"') IS NOT NULL THEN
                EXECUTE 'INSERT INTO inv2_supplier_type SELECT "Id", "SupplierType" FROM inv."Suppliers"';
            END IF;
        END $$;

        -- M-4: an old Cancelled document with no original ledger row was a DISCARDED DRAFT (RV3 / FIX-4 M1). In the new model that
        -- is a Draft with IsActive = false (S2a-9); "Cancelled" means submitted and reversed. Never give it a submit stamp.

        -- ---------------------------------------------------------------- receipts → Receipt / Donation (1) or Purchase (2)
        INSERT INTO inv."StockEntries" ("Id", "Number", "EntryType", "Purpose", "Status", "PostingDate", "TargetWarehouseId", "SupplierId",
            "PurchaseOrderId", "ContributionKindId", "ReferenceNumber", "Notes", "SeasonId", "CreatedByEmployeeId", "SubmittedByEmployeeId",
            "SubmittedAtUtc", "CancelledByEmployeeId", "CancelledAtUtc", "CancelReason", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT r."Id", r."ReceiptNumber", 1,
               CASE WHEN s."SupplierType" = 1 THEN 2 ELSE 1 END, -- SupplierType.Vendor = 1
               CASE r."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE CASE WHEN t.submitted_at IS NULL THEN 1 ELSE 4 END END,
               r."ReceiptDate", r."WarehouseId", r."SupplierId", r."PurchaseOrderId", r."ContributionKindId", r."ReferenceNumber", r."Notes", r."SeasonId",
               r."ReceivedByEmployeeId",
               CASE WHEN t.submitted_at IS NOT NULL OR r."Status" = 2 THEN r."ConfirmedByEmployeeId" END,
               CASE WHEN r."Status" = 2 THEN coalesce(t.submitted_at, r."UpdatedAtUtc", r."CreatedAtUtc") WHEN r."Status" = 3 THEN t.submitted_at END,
               r."CancelledByEmployeeId",
               CASE WHEN r."Status" = 3 THEN coalesce(t.cancelled_at, r."UpdatedAtUtc", r."CreatedAtUtc") END,
               r."CancelReason",
               r."IsActive" AND NOT (r."Status" = 3 AND t.submitted_at IS NULL),
               r."CreatedAtUtc", r."UpdatedAtUtc"
        FROM inv."StockReceipts" r
        LEFT JOIN inv2_supplier_type s ON s."Id" = r."SupplierId"
        LEFT JOIN inv2_doc_times t ON t.doc_type = 'StockReceipt' AND t.doc_id = r."Id";

        -- A6: a posted receipt's lines are its ORIGINAL ledger rows (one per line, with the batch each line really went into); the
        -- user's inputs (unit value, serials, notes) come from the old line. M-3: a ledger row and an old line are paired within the
        -- same (receipt, product, QUANTITY) - one ledger row per line, same quantity - and inside that the batch (number, then unit
        -- value: an implicit batch is keyed on it) lines them up first (Z review); only the order breaks what is left.
        CREATE TEMP TABLE inv2_receipt_lines ON COMMIT DROP AS
        SELECT x.txn_id, x."ReceiptId", x."ProductId", x."Quantity", x."BatchId", x."TransactionDate", i."Id" AS item_id
        FROM (
            SELECT t."Id" AS txn_id, t."SourceDocumentId" AS "ReceiptId", t."ProductId", t."Quantity", t."BatchId", t."TransactionDate",
                   row_number() OVER (PARTITION BY t."SourceDocumentId", t."ProductId", t."Quantity"
                                      ORDER BY pb."BatchNumber", pb."UnitValue" NULLS FIRST, t."TransactionDate", t."Id") AS rn
            FROM inv."StockTransactions" t
            JOIN inv."ProductBatches" pb ON pb."Id" = t."BatchId"
            WHERE t."SourceDocumentType" = 'StockReceipt' AND t."TransactionType" = 1 AND t."ReversalOfTransactionId" IS NULL
        ) x
        LEFT JOIN (
            SELECT ri."Id", ri."ReceiptId", ri."ProductId", ri."Quantity",
                   row_number() OVER (PARTITION BY ri."ReceiptId", ri."ProductId", ri."Quantity"
                                      ORDER BY COALESCE(NULLIF(btrim(ri."BatchNumber"), ''), '(none)'), ri."UnitValue" NULLS FIRST, ri."CreatedAtUtc", ri."Id") AS rn
            FROM inv."StockReceiptItems" ri
        ) i ON i."ReceiptId" = x."ReceiptId" AND i."ProductId" = x."ProductId" AND i."Quantity" = x."Quantity" AND i.rn = x.rn;

        INSERT INTO inv."StockEntryItems" ("Id", "EntryId", "LineNo", "ProductId", "Quantity", "BatchId", "IsBatchOverridden", "BatchNumber",
            "ExpiryDate", "UnitValue", "SerialNumbers", "Notes", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT gen_random_uuid(), l."ReceiptId", row_number() OVER (PARTITION BY l."ReceiptId" ORDER BY l."TransactionDate", l.txn_id), l."ProductId",
               l."Quantity", l."BatchId", false,
               NULLIF(b."BatchNumber", '(none)'), -- M-6: an implicit batch's sentinel number is not a line's batch number
               b."ExpiryDate", i."UnitValue", i."SerialNumbers", i."Notes", true, l."TransactionDate", NULL
        FROM inv2_receipt_lines l
        JOIN inv."ProductBatches" b ON b."Id" = l."BatchId"
        LEFT JOIN inv."StockReceiptItems" i ON i."Id" = l.item_id;

        -- A never-posted receipt keeps its old lines with no batch.
        INSERT INTO inv."StockEntryItems" ("Id", "EntryId", "LineNo", "ProductId", "Quantity", "BatchId", "IsBatchOverridden", "BatchNumber",
            "ExpiryDate", "UnitValue", "SerialNumbers", "Notes", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT i."Id", i."ReceiptId", row_number() OVER (PARTITION BY i."ReceiptId" ORDER BY i."CreatedAtUtc", i."Id"), i."ProductId", i."Quantity", NULL, false,
               i."BatchNumber", i."ExpiryDate", i."UnitValue", i."SerialNumbers", i."Notes", i."IsActive", i."CreatedAtUtc", i."UpdatedAtUtc"
        FROM inv."StockReceiptItems" i
        WHERE NOT EXISTS (SELECT 1 FROM inv."StockTransactions" t
                          WHERE t."SourceDocumentType" = 'StockReceipt' AND t."SourceDocumentId" = i."ReceiptId" AND t."ReversalOfTransactionId" IS NULL);

        -- ---------------------------------------------------------------- distributions → Issue / Family (10); proof → Attachments
        INSERT INTO inv."StockEntries" ("Id", "Number", "EntryType", "Purpose", "Status", "PostingDate", "SourceWarehouseId", "FamilyId",
            "StockSource", "StockSourceSupplierId", "Notes", "CreatedByEmployeeId", "SubmittedByEmployeeId", "SubmittedAtUtc", "CancelledAtUtc",
            "CancelReason", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT d."Id", d."DistributionNumber", 2, 10,
               CASE d."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE CASE WHEN t.submitted_at IS NULL THEN 1 ELSE 4 END END,
               d."DistributionDate", d."WarehouseId",
               d."FamilyId", d."Source", CASE WHEN d."Source" = 1 THEN d."SourceSupplierId" END, d."Notes", d."IssuedByEmployeeId",
               CASE WHEN d."Status" = 2 OR t.submitted_at IS NOT NULL THEN d."IssuedByEmployeeId" END,
               CASE WHEN d."Status" = 2 THEN coalesce(t.submitted_at, d."UpdatedAtUtc", d."CreatedAtUtc") WHEN d."Status" = 3 THEN t.submitted_at END,
               CASE WHEN d."Status" = 3 THEN coalesce(t.cancelled_at, d."UpdatedAtUtc", d."CreatedAtUtc") END,
               d."CancelReason", d."IsActive" AND NOT (d."Status" = 3 AND t.submitted_at IS NULL), d."CreatedAtUtc", d."UpdatedAtUtc"
        FROM inv."Distributions" d
        LEFT JOIN inv2_doc_times t ON t.doc_type = 'Distribution' AND t.doc_id = d."Id";

        INSERT INTO inv."StockEntryItems" ("Id", "EntryId", "LineNo", "ProductId", "Quantity", "BatchId", "IsBatchOverridden", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT i."Id", i."DistributionId", row_number() OVER (PARTITION BY i."DistributionId" ORDER BY i."CreatedAtUtc", i."Id"), i."ProductId", i."Quantity",
               i."BatchId", i."IsBatchOverridden", i."IsActive", i."CreatedAtUtc", i."UpdatedAtUtc"
        FROM inv."DistributionItems" i;

        -- M-7: only the distribution's current proof (ProofFileId) stays live - before INV-FIX-1/H8 a replaced proof stayed active.
        INSERT INTO inv."Attachments" ("Id", "OwnerType", "OwnerId", "Kind", "OriginalName", "RelativePath", "ContentType", "SizeBytes", "Sha256",
            "UploadedByEmployeeId", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT p."Id", 1, p."DistributionId", 1, p."OriginalName", p."RelativePath", p."ContentType", p."SizeBytes", p."Sha256", p."UploadedByEmployeeId",
               p."IsActive" AND d."ProofFileId" IS NOT DISTINCT FROM p."Id", p."CreatedAtUtc", p."UpdatedAtUtc"
        FROM inv."DistributionProofFiles" p
        JOIN inv."Distributions" d ON d."Id" = p."DistributionId";

        -- ---------------------------------------------------------------- returns → Receipt / FamilyReturn (3) or Issue / SupplierReturn (12)
        INSERT INTO inv."StockEntries" ("Id", "Number", "EntryType", "Purpose", "Status", "PostingDate", "SourceWarehouseId", "TargetWarehouseId",
            "SupplierId", "FamilyId", "SourceEntryId", "Reason", "Notes", "CreatedByEmployeeId", "SubmittedByEmployeeId", "SubmittedAtUtc",
            "CancelledByEmployeeId", "CancelledAtUtc", "CancelReason", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT r."Id", r."ReturnNumber",
               CASE r."Direction" WHEN 1 THEN 1 ELSE 2 END,
               CASE r."Direction" WHEN 1 THEN 3 ELSE 12 END,
               CASE r."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE CASE WHEN t.submitted_at IS NULL THEN 1 ELSE 4 END END,
               r."ReturnDate",
               CASE WHEN r."Direction" = 2 THEN r."WarehouseId" END,
               CASE WHEN r."Direction" = 1 THEN r."WarehouseId" END,
               CASE WHEN r."Direction" = 2 THEN r."SupplierId" END,
               CASE WHEN r."Direction" = 1 THEN r."FamilyId" END,
               CASE WHEN r."Direction" = 1 THEN r."SourceDistributionId" END,
               r."Reason", r."Notes", r."PerformedByEmployeeId",
               CASE WHEN r."Status" = 2 OR t.submitted_at IS NOT NULL THEN r."ConfirmedByEmployeeId" END,
               CASE WHEN r."Status" = 2 THEN coalesce(t.submitted_at, r."UpdatedAtUtc", r."CreatedAtUtc") WHEN r."Status" = 3 THEN t.submitted_at END,
               r."CancelledByEmployeeId",
               CASE WHEN r."Status" = 3 THEN coalesce(t.cancelled_at, r."UpdatedAtUtc", r."CreatedAtUtc") END,
               r."CancelReason", r."IsActive" AND NOT (r."Status" = 3 AND t.submitted_at IS NULL), r."CreatedAtUtc", r."UpdatedAtUtc"
        FROM inv."StockReturns" r
        LEFT JOIN inv2_doc_times t ON t.doc_type = 'StockReturn' AND t.doc_id = r."Id";

        INSERT INTO inv."StockEntryItems" ("Id", "EntryId", "LineNo", "ProductId", "Quantity", "BatchId", "IsBatchOverridden", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT i."Id", i."ReturnId", row_number() OVER (PARTITION BY i."ReturnId" ORDER BY i."CreatedAtUtc", i."Id"), i."ProductId", i."Quantity", i."BatchId", false,
               i."IsActive", i."CreatedAtUtc", i."UpdatedAtUtc"
        FROM inv."StockReturnItems" i;

        -- ---------------------------------------------------------------- transfers → Transfer (20): Dispatched → InTransit, Received → Submitted
        -- M-2: a local date is (instant AT TIME ZONE 'Africa/Cairo')::date - the organisation's calendar (OrganizationCalendar).
        INSERT INTO inv."StockEntries" ("Id", "Number", "EntryType", "Purpose", "Status", "PostingDate", "SourceWarehouseId", "TargetWarehouseId",
            "Reason", "Notes", "SubmittedByEmployeeId", "SubmittedAtUtc", "ReceivedOn", "ReceivedByEmployeeId", "CancelledAtUtc", "CancelReason",
            "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT x."Id", x."TransferNumber", 3, 20,
               CASE x."Status" WHEN 1 THEN 1 WHEN 2 THEN 3 WHEN 3 THEN 2 ELSE CASE WHEN x."DispatchDate" IS NULL THEN 1 ELSE 4 END END,
               coalesce(x."DispatchDate", (x."CreatedAtUtc" AT TIME ZONE 'Africa/Cairo')::date),
               x."SourceWarehouseId", x."DestinationWarehouseId", x."DiscrepancyReason", x."Notes", x."DispatchedByEmployeeId",
               CASE WHEN x."DispatchDate" IS NOT NULL THEN coalesce(t.submitted_at, x."UpdatedAtUtc", x."CreatedAtUtc") END,
               x."ReceiptDate", x."ReceivedByEmployeeId",
               CASE WHEN x."Status" = 4 THEN coalesce(t.cancelled_at, x."UpdatedAtUtc", x."CreatedAtUtc") END,
               NULL,
               x."IsActive" AND NOT (x."Status" = 4 AND x."DispatchDate" IS NULL), x."CreatedAtUtc", x."UpdatedAtUtc"
        FROM inv."StockTransfers" x
        LEFT JOIN inv2_doc_times t ON t.doc_type = 'StockTransfer' AND t.doc_id = x."Id";

        INSERT INTO inv."StockEntryItems" ("Id", "EntryId", "LineNo", "ProductId", "Quantity", "BatchId", "IsBatchOverridden", "ReceivedQuantity",
            "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT i."Id", i."TransferId", row_number() OVER (PARTITION BY i."TransferId" ORDER BY i."CreatedAtUtc", i."Id"), i."ProductId", i."DispatchedQuantity", i."BatchId",
               false, i."ReceivedQuantity", i."IsActive", i."CreatedAtUtc", i."UpdatedAtUtc"
        FROM inv."StockTransferItems" i;

        -- ---------------------------------------------------------------- kitchen issues → Issue / Kitchen (11)
        INSERT INTO inv."StockEntries" ("Id", "Number", "EntryType", "Purpose", "Status", "PostingDate", "SourceWarehouseId", "KitchenId",
            "KitchenRequestId", "CreatedByEmployeeId", "SubmittedByEmployeeId", "SubmittedAtUtc", "CancelledAtUtc", "CancelReason", "IsActive",
            "CreatedAtUtc", "UpdatedAtUtc")
        SELECT k."Id", k."Number", 2, 11,
               CASE k."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE CASE WHEN t.submitted_at IS NULL THEN 1 ELSE 4 END END,
               (coalesce(t.submitted_at, k."CreatedAtUtc") AT TIME ZONE 'Africa/Cairo')::date,
               k."WarehouseId", k."KitchenId", k."RequestId", k."IssuedByEmployeeId",
               CASE WHEN k."Status" = 2 OR t.submitted_at IS NOT NULL THEN k."IssuedByEmployeeId" END,
               CASE WHEN k."Status" = 2 THEN coalesce(t.submitted_at, k."UpdatedAtUtc", k."CreatedAtUtc") WHEN k."Status" = 3 THEN t.submitted_at END,
               CASE WHEN k."Status" = 3 THEN coalesce(t.cancelled_at, k."UpdatedAtUtc", k."CreatedAtUtc") END,
               k."CancelReason", k."IsActive" AND NOT (k."Status" = 3 AND t.submitted_at IS NULL), k."CreatedAtUtc", k."UpdatedAtUtc"
        FROM inv."KitchenIssues" k
        LEFT JOIN inv2_doc_times t ON t.doc_type = 'KitchenIssue' AND t.doc_id = k."Id";

        INSERT INTO inv."StockEntryItems" ("Id", "EntryId", "LineNo", "ProductId", "Quantity", "BatchId", "IsBatchOverridden", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT i."Id", i."IssueId", row_number() OVER (PARTITION BY i."IssueId" ORDER BY i."CreatedAtUtc", i."Id"), i."ProductId", i."Quantity", i."BatchId",
               i."IsBatchOverridden", i."IsActive", i."CreatedAtUtc", i."UpdatedAtUtc"
        FROM inv."KitchenIssueItems" i;

        -- ---------------------------------------------------------------- kitchen return receipts → Receipt / KitchenReturn (4)
        INSERT INTO inv."StockEntries" ("Id", "Number", "EntryType", "Purpose", "Status", "PostingDate", "TargetWarehouseId", "KitchenId",
            "ExternalRefType", "ExternalRefId", "ExternalRefNumber", "ReferenceNumber", "Reason", "SubmittedAtUtc", "ReceivedOn", "IsActive",
            "CreatedAtUtc", "UpdatedAtUtc")
        SELECT k."Id", k."Number", 1, 4, CASE k."Status" WHEN 1 THEN 1 ELSE 2 END,
               (k."CreatedAtUtc" AT TIME ZONE 'Africa/Cairo')::date,
               k."WarehouseId", k."KitchenId", 'KitchenMaterialReturn', k."SourceReturnId", k."SourceReturnNumber", k."SourceReturnNumber",
               k."DiscrepancyReason",
               CASE WHEN k."Status" = 2 THEN coalesce(t.submitted_at, k."UpdatedAtUtc", k."CreatedAtUtc") END,
               CASE WHEN k."Status" = 2 THEN (coalesce(t.submitted_at, k."UpdatedAtUtc", k."CreatedAtUtc") AT TIME ZONE 'Africa/Cairo')::date END,
               k."IsActive", k."CreatedAtUtc", k."UpdatedAtUtc"
        FROM inv."KitchenReturnReceipts" k
        LEFT JOIN inv2_doc_times t ON t.doc_type = 'KitchenReturnReceipt' AND t.doc_id = k."Id";

        INSERT INTO inv."StockEntryItems" ("Id", "EntryId", "LineNo", "ProductId", "Quantity", "BatchId", "IsBatchOverridden", "ReceivedQuantity",
            "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT i."Id", i."ReceiptId", row_number() OVER (PARTITION BY i."ReceiptId" ORDER BY i."CreatedAtUtc", i."Id"), i."ProductId", i."ReturnedQty", i."SourceBatchId",
               false, i."ReceivedQty", i."IsActive", i."CreatedAtUtc", i."UpdatedAtUtc"
        FROM inv."KitchenReturnReceiptItems" i;

        -- ---------------------------------------------------------------- adjustments → StockCounts (P5; reasons 1..7 equal, S1-5)
        -- M-4: a Cancelled adjustment was always a discarded Draft (no ledger row) → Draft, IsActive false. M-8: the auto-confirmed
        -- transit-loss record has no ledger row and no UpdatedAtUtc → its submit stamp falls back to CreatedAtUtc.
        INSERT INTO inv."StockCounts" ("Id", "Number", "WarehouseId", "CountDate", "IsOpening", "Reason", "ReasonText", "Status", "CreatedByEmployeeId",
            "SubmittedByEmployeeId", "SubmittedAtUtc", "CancelledAtUtc", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT a."Id", a."AdjustmentNumber", a."WarehouseId", a."AdjustmentDate", false, a."Reason", a."ReasonText",
               CASE a."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE CASE WHEN t.submitted_at IS NULL THEN 1 ELSE 3 END END,
               a."CreatedByEmployeeId", a."ConfirmedByEmployeeId",
               CASE WHEN a."Status" = 2 THEN coalesce(t.submitted_at, a."UpdatedAtUtc", a."CreatedAtUtc") WHEN a."Status" = 3 THEN t.submitted_at END,
               CASE WHEN a."Status" = 3 AND t.submitted_at IS NOT NULL THEN coalesce(t.cancelled_at, a."UpdatedAtUtc", a."CreatedAtUtc") END,
               a."IsActive" AND NOT (a."Status" = 3 AND t.submitted_at IS NULL), a."CreatedAtUtc", a."UpdatedAtUtc"
        FROM inv."StockAdjustments" a
        LEFT JOIN inv2_doc_times t ON t.doc_type = 'StockAdjustment' AND t.doc_id = a."Id";

        INSERT INTO inv."StockCountItems" ("Id", "CountId", "ProductId", "BatchId", "SystemQuantity", "CountedQuantity", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT i."Id", i."AdjustmentId", i."ProductId", i."BatchId", i."SystemQuantity", i."CountedQuantity", i."IsActive", i."CreatedAtUtc", i."UpdatedAtUtc"
        FROM inv."StockAdjustmentItems" i;

        -- ---------------------------------------------------------------- the ledger: SourceDocumentType only (the sanctioned exception)
        ALTER TABLE inv."StockTransactions" DISABLE TRIGGER trg_stock_transactions_immutable;
        UPDATE inv."StockTransactions"
        SET "SourceDocumentType" = CASE WHEN "SourceDocumentType" = 'StockAdjustment' THEN 'StockCount' ELSE 'StockEntry' END
        WHERE "SourceDocumentType" IN ('StockReceipt', 'Distribution', 'StockReturn', 'StockTransfer', 'StockAdjustment', 'KitchenIssue', 'KitchenReturnReceipt');
        ALTER TABLE inv."StockTransactions" ENABLE TRIGGER trg_stock_transactions_immutable;

        -- ---------------------------------------------------------------- backfill SourceEntryId (S2: batches and units point at the entry)
        UPDATE inv."ProductBatches" SET "SourceEntryId" = "SourceReceiptId" WHERE "SourceReceiptId" IS NOT NULL AND "SourceEntryId" IS NULL;
        UPDATE inv."LendableUnits" SET "SourceEntryId" = "SourceReceiptId" WHERE "SourceReceiptId" IS NOT NULL AND "SourceEntryId" IS NULL;

        -- ---------------------------------------------------------------- post-checks: any failure aborts the whole migration
        DO $$
        DECLARE n bigint;
        BEGIN
            -- the trigger is enabled again
            IF (SELECT tgenabled FROM pg_trigger WHERE tgname = 'trg_stock_transactions_immutable' AND tgrelid = 'inv."StockTransactions"'::regclass) <> 'O' THEN
                RAISE EXCEPTION 'INV2-S5: the ledger immutability trigger is not enabled';
            END IF;
            -- no old SourceDocumentType remains
            SELECT count(*) INTO n FROM inv."StockTransactions"
            WHERE "SourceDocumentType" IN ('StockReceipt', 'Distribution', 'StockReturn', 'StockTransfer', 'StockAdjustment', 'KitchenIssue', 'KitchenReturnReceipt');
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % ledger rows still name an old document type', n; END IF;
            -- every StockEntry / StockCount ledger row resolves
            SELECT count(*) INTO n FROM inv."StockTransactions" t
            WHERE (t."SourceDocumentType" = 'StockEntry' AND NOT EXISTS (SELECT 1 FROM inv."StockEntries" e WHERE e."Id" = t."SourceDocumentId"))
               OR (t."SourceDocumentType" = 'StockCount' AND NOT EXISTS (SELECT 1 FROM inv."StockCounts" c WHERE c."Id" = t."SourceDocumentId"));
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % ledger rows do not resolve to an entry or a count', n; END IF;

            -- M-8: every old document has exactly its new row (same id and number) with the expected status and active flag; "posted"
            -- = it has an original ledger row (doc_times). The join runs from the old table, so a missing new row is caught too.
            SELECT count(*) INTO n FROM inv."StockReceipts" o LEFT JOIN inv."StockEntries" e ON e."Id" = o."Id"
                LEFT JOIN inv2_doc_times t ON t.doc_type = 'StockReceipt' AND t.doc_id = o."Id"
            WHERE e."Id" IS NULL OR e."Number" <> o."ReceiptNumber"
               OR e."Status" <> CASE o."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE CASE WHEN t.submitted_at IS NULL THEN 1 ELSE 4 END END
               OR e."IsActive" <> (o."IsActive" AND NOT (o."Status" = 3 AND t.submitted_at IS NULL))
               OR (e."SubmittedAtUtc" IS NULL) <> (o."Status" = 1 OR t.submitted_at IS NULL AND o."Status" = 3);
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % receipts do not map', n; END IF;
            SELECT count(*) INTO n FROM inv."Distributions" o LEFT JOIN inv."StockEntries" e ON e."Id" = o."Id"
                LEFT JOIN inv2_doc_times t ON t.doc_type = 'Distribution' AND t.doc_id = o."Id"
            WHERE e."Id" IS NULL OR e."Number" <> o."DistributionNumber"
               OR e."Status" <> CASE o."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE CASE WHEN t.submitted_at IS NULL THEN 1 ELSE 4 END END
               OR e."IsActive" <> (o."IsActive" AND NOT (o."Status" = 3 AND t.submitted_at IS NULL));
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % distributions do not map', n; END IF;
            SELECT count(*) INTO n FROM inv."StockReturns" o LEFT JOIN inv."StockEntries" e ON e."Id" = o."Id"
                LEFT JOIN inv2_doc_times t ON t.doc_type = 'StockReturn' AND t.doc_id = o."Id"
            WHERE e."Id" IS NULL OR e."Number" <> o."ReturnNumber"
               OR e."Status" <> CASE o."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE CASE WHEN t.submitted_at IS NULL THEN 1 ELSE 4 END END
               OR e."IsActive" <> (o."IsActive" AND NOT (o."Status" = 3 AND t.submitted_at IS NULL));
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % returns do not map', n; END IF;
            SELECT count(*) INTO n FROM inv."StockTransfers" o LEFT JOIN inv."StockEntries" e ON e."Id" = o."Id"
            WHERE e."Id" IS NULL OR e."Number" <> o."TransferNumber"
               OR e."Status" <> CASE o."Status" WHEN 1 THEN 1 WHEN 2 THEN 3 WHEN 3 THEN 2 ELSE CASE WHEN o."DispatchDate" IS NULL THEN 1 ELSE 4 END END
               OR e."IsActive" <> (o."IsActive" AND NOT (o."Status" = 4 AND o."DispatchDate" IS NULL));
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % transfers do not map', n; END IF;
            SELECT count(*) INTO n FROM inv."KitchenIssues" o LEFT JOIN inv."StockEntries" e ON e."Id" = o."Id"
                LEFT JOIN inv2_doc_times t ON t.doc_type = 'KitchenIssue' AND t.doc_id = o."Id"
            WHERE e."Id" IS NULL OR e."Number" <> o."Number"
               OR e."Status" <> CASE o."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE CASE WHEN t.submitted_at IS NULL THEN 1 ELSE 4 END END
               OR e."IsActive" <> (o."IsActive" AND NOT (o."Status" = 3 AND t.submitted_at IS NULL));
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % kitchen issues do not map', n; END IF;
            SELECT count(*) INTO n FROM inv."KitchenReturnReceipts" o LEFT JOIN inv."StockEntries" e ON e."Id" = o."Id"
            WHERE e."Id" IS NULL OR e."Number" <> o."Number" OR e."Status" <> CASE o."Status" WHEN 1 THEN 1 ELSE 2 END OR e."IsActive" <> o."IsActive"
               OR e."PostingDate" <> (o."CreatedAtUtc" AT TIME ZONE 'Africa/Cairo')::date;
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % kitchen return receipts do not map', n; END IF;
            SELECT count(*) INTO n FROM inv."StockAdjustments" o LEFT JOIN inv."StockCounts" c ON c."Id" = o."Id"
                LEFT JOIN inv2_doc_times t ON t.doc_type = 'StockAdjustment' AND t.doc_id = o."Id"
            WHERE c."Id" IS NULL OR c."Number" <> o."AdjustmentNumber"
               OR c."Status" <> CASE o."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE CASE WHEN t.submitted_at IS NULL THEN 1 ELSE 3 END END
               OR c."IsActive" <> (o."IsActive" AND NOT (o."Status" = 3 AND t.submitted_at IS NULL))
               OR (o."Status" = 2 AND c."SubmittedAtUtc" IS NULL);
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % adjustments do not map', n; END IF;

            -- M-3: every original receipt ledger row found its old line, and every old line of a posted receipt was used once.
            SELECT count(*) INTO n FROM inv2_receipt_lines WHERE item_id IS NULL;
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % receipt ledger rows have no old line of the same product and quantity', n; END IF;
            SELECT count(*) INTO n FROM inv."StockReceiptItems" i
            WHERE EXISTS (SELECT 1 FROM inv2_doc_times t WHERE t.doc_type = 'StockReceipt' AND t.doc_id = i."ReceiptId" AND t.submitted_at IS NOT NULL)
              AND NOT EXISTS (SELECT 1 FROM inv2_receipt_lines l WHERE l.item_id = i."Id");
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % old lines of posted receipts were not carried over', n; END IF;
            SELECT count(*) INTO n FROM inv."StockEntryItems" i
            WHERE i."SerialNumbers" IS NOT NULL AND cardinality(i."SerialNumbers") > 0 AND cardinality(i."SerialNumbers") <> i."Quantity"
              AND i."EntryId" IN (SELECT "Id" FROM inv."StockReceipts");
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % migrated lendable lines have a serial count different from the quantity', n; END IF;
            -- a posted receipt's lines carry exactly its ledger quantity, per product and batch (both directions)
            SELECT count(*) INTO n FROM (
                (SELECT t."SourceDocumentId", t."ProductId", t."BatchId", sum(t."Quantity") q FROM inv."StockTransactions" t
                 JOIN inv."StockReceipts" r ON r."Id" = t."SourceDocumentId"
                 WHERE t."SourceDocumentType" = 'StockEntry' AND t."TransactionType" = 1 AND t."ReversalOfTransactionId" IS NULL GROUP BY 1, 2, 3
                 EXCEPT SELECT i."EntryId", i."ProductId", i."BatchId", sum(i."Quantity") FROM inv."StockEntryItems" i
                 JOIN inv."StockReceipts" r ON r."Id" = i."EntryId" WHERE i."BatchId" IS NOT NULL GROUP BY 1, 2, 3)
                UNION ALL
                (SELECT i."EntryId", i."ProductId", i."BatchId", sum(i."Quantity") FROM inv."StockEntryItems" i
                 JOIN inv."StockReceipts" r ON r."Id" = i."EntryId" WHERE i."BatchId" IS NOT NULL GROUP BY 1, 2, 3
                 EXCEPT SELECT t."SourceDocumentId", t."ProductId", t."BatchId", sum(t."Quantity") FROM inv."StockTransactions" t
                 JOIN inv."StockReceipts" r ON r."Id" = t."SourceDocumentId"
                 WHERE t."SourceDocumentType" = 'StockEntry' AND t."TransactionType" = 1 AND t."ReversalOfTransactionId" IS NULL GROUP BY 1, 2, 3)) x;
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % receipt line groups disagree with the ledger', n; END IF;
            -- every other item table: one new line per old line (same id)
            SELECT count(*) INTO n FROM (
                SELECT "Id" FROM inv."DistributionItems" UNION ALL SELECT "Id" FROM inv."StockReturnItems" UNION ALL SELECT "Id" FROM inv."StockTransferItems"
                UNION ALL SELECT "Id" FROM inv."KitchenIssueItems" UNION ALL SELECT "Id" FROM inv."KitchenReturnReceiptItems") o
            WHERE NOT EXISTS (SELECT 1 FROM inv."StockEntryItems" i WHERE i."Id" = o."Id");
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % old lines have no stock entry line', n; END IF;
            SELECT count(*) INTO n FROM inv."StockAdjustmentItems" o WHERE NOT EXISTS (SELECT 1 FROM inv."StockCountItems" i WHERE i."Id" = o."Id");
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % adjustment lines have no count line', n; END IF;
            SELECT count(*) INTO n FROM inv."DistributionProofFiles" p WHERE NOT EXISTS (SELECT 1 FROM inv."Attachments" a WHERE a."Id" = p."Id");
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % proof files have no attachment', n; END IF;
            -- old numbers never collide with the new series (owner S5)
            SELECT count(*) INTO n FROM inv."StockEntries" WHERE "Number" ~ '^(IN|OUT|TRF|CNT)-' AND "Id" IN (
                SELECT "Id" FROM inv."StockReceipts" UNION ALL SELECT "Id" FROM inv."Distributions" UNION ALL SELECT "Id" FROM inv."StockReturns"
                UNION ALL SELECT "Id" FROM inv."StockTransfers" UNION ALL SELECT "Id" FROM inv."KitchenIssues" UNION ALL SELECT "Id" FROM inv."KitchenReturnReceipts");
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: an old number uses a new prefix'; END IF;
        END $$;

        -- ---------------------------------------------------------------- the old tables keep their data in inv_legacy (D9)
        ALTER TABLE inv."ProductBatches" DROP CONSTRAINT IF EXISTS "FK_ProductBatches_StockReceipts_SourceReceiptId";
        ALTER TABLE inv."LendableUnits" DROP CONSTRAINT IF EXISTS "FK_LendableUnits_StockReceipts_SourceReceiptId";
        CREATE SCHEMA IF NOT EXISTS inv_legacy;
        ALTER TABLE inv."StockReceiptItems" SET SCHEMA inv_legacy;
        ALTER TABLE inv."StockReceipts" SET SCHEMA inv_legacy;
        ALTER TABLE inv."DistributionProofFiles" SET SCHEMA inv_legacy;
        ALTER TABLE inv."StockReturnItems" SET SCHEMA inv_legacy;
        ALTER TABLE inv."StockReturns" SET SCHEMA inv_legacy;
        ALTER TABLE inv."DistributionItems" SET SCHEMA inv_legacy;
        ALTER TABLE inv."Distributions" SET SCHEMA inv_legacy;
        ALTER TABLE inv."StockTransferItems" SET SCHEMA inv_legacy;
        ALTER TABLE inv."StockTransfers" SET SCHEMA inv_legacy;
        ALTER TABLE inv."StockAdjustmentItems" SET SCHEMA inv_legacy;
        ALTER TABLE inv."StockAdjustments" SET SCHEMA inv_legacy;
        ALTER TABLE inv."KitchenIssueItems" SET SCHEMA inv_legacy;
        ALTER TABLE inv."KitchenIssues" SET SCHEMA inv_legacy;
        ALTER TABLE inv."KitchenReturnReceiptItems" SET SCHEMA inv_legacy;
        ALTER TABLE inv."KitchenReturnReceipts" SET SCHEMA inv_legacy;
        """");

    /// <summary>INV2-S5 Down = scripts/inv2/s5-down.sql (copied verbatim): exact reverse, refuses once a migrated document changed.</summary>
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        """"
        -- INV2-S5 Down (owner A4): the exact reverse of s5-up.sql. The 15 old tables come back from inv_legacy, the migrated
        -- StockEntries / StockCounts (same ids) and their items and proof attachments are removed, the ledger's
        -- SourceDocumentType is restored per old table inside one disabled-trigger window, and the SourceEntryId backfill is
        -- cleared. inv."Stock" and every ledger quantity / product / warehouse / batch are never written.
        -- It refuses (and changes nothing) once a migrated document was acted on through the new API: the old tables could not
        -- record that change.

        DO $$
        DECLARE n bigint;
        BEGIN
            IF to_regclass('inv_legacy."StockReceipts"') IS NULL THEN
                RAISE EXCEPTION 'INV2-S5 Down: inv_legacy is not there - nothing to roll back';
            END IF;
            -- "posted" = the old document has an original ledger row (whatever its SourceDocumentType says now)
            CREATE TEMP TABLE inv2_posted ON COMMIT DROP AS
                SELECT DISTINCT "SourceDocumentId" AS id FROM inv."StockTransactions" WHERE "ReversalOfTransactionId" IS NULL;
            CREATE TEMP TABLE inv2_old ON COMMIT DROP AS
                SELECT o."Id", o."UpdatedAtUtc",
                       CASE o."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE CASE WHEN p.id IS NULL THEN 1 ELSE 4 END END AS status,
                       o."IsActive" AND NOT (o."Status" = 3 AND p.id IS NULL) AS active
                FROM (SELECT "Id", "Status", "IsActive", "UpdatedAtUtc" FROM inv_legacy."StockReceipts"
                      UNION ALL SELECT "Id", "Status", "IsActive", "UpdatedAtUtc" FROM inv_legacy."Distributions"
                      UNION ALL SELECT "Id", "Status", "IsActive", "UpdatedAtUtc" FROM inv_legacy."StockReturns"
                      UNION ALL SELECT "Id", "Status", "IsActive", "UpdatedAtUtc" FROM inv_legacy."KitchenIssues") o
                LEFT JOIN inv2_posted p ON p.id = o."Id"
                UNION ALL
                SELECT x."Id", x."UpdatedAtUtc", CASE x."Status" WHEN 1 THEN 1 WHEN 2 THEN 3 WHEN 3 THEN 2 ELSE CASE WHEN x."DispatchDate" IS NULL THEN 1 ELSE 4 END END,
                       x."IsActive" AND NOT (x."Status" = 4 AND x."DispatchDate" IS NULL)
                FROM inv_legacy."StockTransfers" x
                UNION ALL
                SELECT k."Id", k."UpdatedAtUtc", CASE k."Status" WHEN 1 THEN 1 ELSE 2 END, k."IsActive" FROM inv_legacy."KitchenReturnReceipts" k;
            -- a migrated entry changed after the migration: status, active flag, or any edit (Up copied UpdatedAtUtc; a line edit
            -- touches the header too - MarkLinesChanged)
            SELECT count(*) INTO n FROM inv2_old o JOIN inv."StockEntries" e ON e."Id" = o."Id"
            WHERE e."Status" <> o.status OR e."IsActive" <> o.active OR e."UpdatedAtUtc" IS DISTINCT FROM o."UpdatedAtUtc";
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5 Down: % migrated entries changed after the migration - restore the pre-S5 dump instead', n; END IF;
            SELECT count(*) INTO n FROM inv_legacy."StockAdjustments" a JOIN inv."StockCounts" c ON c."Id" = a."Id"
                LEFT JOIN inv2_posted p ON p.id = a."Id"
            WHERE c."IsActive" <> (a."IsActive" AND NOT (a."Status" = 3 AND p.id IS NULL))
               OR c."Status" <> CASE a."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE CASE WHEN p.id IS NULL THEN 1 ELSE 3 END END
               OR c."UpdatedAtUtc" IS DISTINCT FROM a."UpdatedAtUtc";
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5 Down: % migrated counts changed after the migration - restore the pre-S5 dump instead', n; END IF;
            -- an attachment added to a migrated entry, or a migrated proof whose state changed
            SELECT count(*) INTO n FROM inv."Attachments" a
            WHERE a."OwnerId" IN (SELECT "Id" FROM inv2_old) AND NOT EXISTS (SELECT 1 FROM inv_legacy."DistributionProofFiles" f WHERE f."Id" = a."Id");
            SELECT n + count(*) INTO n FROM inv."Attachments" a JOIN inv_legacy."DistributionProofFiles" f ON f."Id" = a."Id"
            WHERE a."UpdatedAtUtc" IS DISTINCT FROM f."UpdatedAtUtc";
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5 Down: % attachments of migrated entries changed - restore the pre-S5 dump instead', n; END IF;
            -- a new entry that points at a migrated one (a family return on a migrated issue, an amendment) would be orphaned
            SELECT count(*) INTO n FROM inv."StockEntries" e
            WHERE e."Id" NOT IN (SELECT "Id" FROM inv2_old)
              AND (e."SourceEntryId" IN (SELECT "Id" FROM inv2_old) OR e."AmendedFromId" IN (SELECT "Id" FROM inv2_old));
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5 Down: % new entries point at migrated ones - restore the pre-S5 dump instead', n; END IF;
        END $$;

        -- ---------------------------------------------------------------- the old tables come back
        ALTER TABLE inv_legacy."KitchenReturnReceipts" SET SCHEMA inv;
        ALTER TABLE inv_legacy."KitchenReturnReceiptItems" SET SCHEMA inv;
        ALTER TABLE inv_legacy."KitchenIssues" SET SCHEMA inv;
        ALTER TABLE inv_legacy."KitchenIssueItems" SET SCHEMA inv;
        ALTER TABLE inv_legacy."StockAdjustments" SET SCHEMA inv;
        ALTER TABLE inv_legacy."StockAdjustmentItems" SET SCHEMA inv;
        ALTER TABLE inv_legacy."StockTransfers" SET SCHEMA inv;
        ALTER TABLE inv_legacy."StockTransferItems" SET SCHEMA inv;
        ALTER TABLE inv_legacy."Distributions" SET SCHEMA inv;
        ALTER TABLE inv_legacy."DistributionItems" SET SCHEMA inv;
        ALTER TABLE inv_legacy."StockReturns" SET SCHEMA inv;
        ALTER TABLE inv_legacy."StockReturnItems" SET SCHEMA inv;
        ALTER TABLE inv_legacy."DistributionProofFiles" SET SCHEMA inv;
        ALTER TABLE inv_legacy."StockReceipts" SET SCHEMA inv;
        ALTER TABLE inv_legacy."StockReceiptItems" SET SCHEMA inv;
        DROP SCHEMA inv_legacy; -- empty now; refuses (and aborts the rollback) if anything else was put there

        -- ---------------------------------------------------------------- the ledger: SourceDocumentType back, per old table
        ALTER TABLE inv."StockTransactions" DISABLE TRIGGER trg_stock_transactions_immutable;
        UPDATE inv."StockTransactions" t SET "SourceDocumentType" = m.old_type
        FROM (
            SELECT "Id", 'StockReceipt' AS old_type FROM inv."StockReceipts"
            UNION ALL SELECT "Id", 'Distribution' FROM inv."Distributions"
            UNION ALL SELECT "Id", 'StockReturn' FROM inv."StockReturns"
            UNION ALL SELECT "Id", 'StockTransfer' FROM inv."StockTransfers"
            UNION ALL SELECT "Id", 'KitchenIssue' FROM inv."KitchenIssues"
            UNION ALL SELECT "Id", 'KitchenReturnReceipt' FROM inv."KitchenReturnReceipts"
            UNION ALL SELECT "Id", 'StockAdjustment' FROM inv."StockAdjustments"
        ) m
        WHERE t."SourceDocumentId" = m."Id" AND t."SourceDocumentType" IN ('StockEntry', 'StockCount');
        ALTER TABLE inv."StockTransactions" ENABLE TRIGGER trg_stock_transactions_immutable;

        -- ---------------------------------------------------------------- the backfill is cleared
        UPDATE inv."ProductBatches" SET "SourceEntryId" = NULL WHERE "SourceReceiptId" IS NOT NULL AND "SourceEntryId" = "SourceReceiptId";
        UPDATE inv."LendableUnits" SET "SourceEntryId" = NULL WHERE "SourceReceiptId" IS NOT NULL AND "SourceEntryId" = "SourceReceiptId";
        ALTER TABLE inv."ProductBatches" ADD CONSTRAINT "FK_ProductBatches_StockReceipts_SourceReceiptId"
            FOREIGN KEY ("SourceReceiptId") REFERENCES inv."StockReceipts"("Id") ON DELETE RESTRICT;
        ALTER TABLE inv."LendableUnits" ADD CONSTRAINT "FK_LendableUnits_StockReceipts_SourceReceiptId"
            FOREIGN KEY ("SourceReceiptId") REFERENCES inv."StockReceipts"("Id") ON DELETE RESTRICT;

        -- ---------------------------------------------------------------- the migrated rows go (same ids as the old ones)
        DELETE FROM inv."Attachments" WHERE "OwnerType" = 1 AND "Id" IN (SELECT "Id" FROM inv."DistributionProofFiles");
        DELETE FROM inv."StockEntryItems" WHERE "EntryId" IN (
            SELECT "Id" FROM inv."StockReceipts" UNION ALL SELECT "Id" FROM inv."Distributions" UNION ALL SELECT "Id" FROM inv."StockReturns"
            UNION ALL SELECT "Id" FROM inv."StockTransfers" UNION ALL SELECT "Id" FROM inv."KitchenIssues" UNION ALL SELECT "Id" FROM inv."KitchenReturnReceipts");
        DELETE FROM inv."StockEntries" WHERE "Id" IN (
            SELECT "Id" FROM inv."StockReceipts" UNION ALL SELECT "Id" FROM inv."Distributions" UNION ALL SELECT "Id" FROM inv."StockReturns"
            UNION ALL SELECT "Id" FROM inv."StockTransfers" UNION ALL SELECT "Id" FROM inv."KitchenIssues" UNION ALL SELECT "Id" FROM inv."KitchenReturnReceipts");
        DELETE FROM inv."StockCountItems" WHERE "CountId" IN (SELECT "Id" FROM inv."StockAdjustments");
        DELETE FROM inv."StockCounts" WHERE "Id" IN (SELECT "Id" FROM inv."StockAdjustments");

        DO $$
        DECLARE n bigint;
        BEGIN
            IF (SELECT tgenabled FROM pg_trigger WHERE tgname = 'trg_stock_transactions_immutable' AND tgrelid = 'inv."StockTransactions"'::regclass) <> 'O' THEN
                RAISE EXCEPTION 'INV2-S5 Down: the ledger immutability trigger is not enabled';
            END IF;
            SELECT count(*) INTO n FROM inv."StockTransactions" t
            WHERE (t."SourceDocumentType" = 'StockEntry' AND NOT EXISTS (SELECT 1 FROM inv."StockEntries" e WHERE e."Id" = t."SourceDocumentId"))
               OR (t."SourceDocumentType" = 'StockCount' AND NOT EXISTS (SELECT 1 FROM inv."StockCounts" c WHERE c."Id" = t."SourceDocumentId"));
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5 Down: % ledger rows do not resolve', n; END IF;
        END $$;
        """");
}
