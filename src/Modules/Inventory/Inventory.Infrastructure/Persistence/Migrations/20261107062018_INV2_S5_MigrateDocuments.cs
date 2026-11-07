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

        -- Timestamps the old tables never stored: a document was submitted when its first original ledger row was written, and
        -- cancelled when its first reversal was written (else its last update).
        CREATE TEMP TABLE inv2_doc_times ON COMMIT DROP AS
        SELECT "SourceDocumentType" AS doc_type, "SourceDocumentId" AS doc_id,
               min("TransactionDate") FILTER (WHERE "ReversalOfTransactionId" IS NULL) AS submitted_at,
               min("TransactionDate") FILTER (WHERE "ReversalOfTransactionId" IS NOT NULL) AS cancelled_at
        FROM inv."StockTransactions"
        WHERE "SourceDocumentType" IN ('StockReceipt', 'Distribution', 'StockReturn', 'StockTransfer', 'StockAdjustment', 'KitchenIssue', 'KitchenReturnReceipt')
        GROUP BY 1, 2;

        -- ---------------------------------------------------------------- receipts → Receipt / Donation (1) or Purchase (2)
        INSERT INTO inv."StockEntries" ("Id", "Number", "EntryType", "Purpose", "Status", "PostingDate", "TargetWarehouseId", "SupplierId",
            "PurchaseOrderId", "ContributionKindId", "ReferenceNumber", "Notes", "SeasonId", "CreatedByEmployeeId", "SubmittedByEmployeeId",
            "SubmittedAtUtc", "CancelledByEmployeeId", "CancelledAtUtc", "CancelReason", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT r."Id", r."ReceiptNumber", 1,
               CASE WHEN s."SupplierType" = 1 THEN 2 ELSE 1 END, -- SupplierType.Vendor = 1
               CASE r."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE 4 END,
               r."ReceiptDate", r."WarehouseId", r."SupplierId", r."PurchaseOrderId", r."ContributionKindId", r."ReferenceNumber", r."Notes", r."SeasonId",
               r."ReceivedByEmployeeId", r."ConfirmedByEmployeeId",
               CASE WHEN r."Status" <> 1 THEN coalesce(t.submitted_at, r."UpdatedAtUtc") END,
               r."CancelledByEmployeeId",
               CASE WHEN r."Status" = 3 THEN coalesce(t.cancelled_at, r."UpdatedAtUtc", r."CreatedAtUtc") END,
               r."CancelReason", r."IsActive", r."CreatedAtUtc", r."UpdatedAtUtc"
        FROM inv."StockReceipts" r
        LEFT JOIN sup."Suppliers" s ON s."Id" = r."SupplierId"
        LEFT JOIN inv2_doc_times t ON t.doc_type = 'StockReceipt' AND t.doc_id = r."Id";

        -- A6: a confirmed (or confirmed-then-cancelled) receipt's lines are its ORIGINAL ledger rows (one per line, with the batch
        -- each line really went into); the user's inputs (unit value, serials, notes) come from the old line paired in line order
        -- per product. A never-confirmed receipt keeps its old lines with no batch.
        INSERT INTO inv."StockEntryItems" ("Id", "EntryId", "LineNo", "ProductId", "Quantity", "BatchId", "IsBatchOverridden", "BatchNumber",
            "ExpiryDate", "UnitValue", "SerialNumbers", "Notes", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT gen_random_uuid(), x."ReceiptId", row_number() OVER (PARTITION BY x."ReceiptId" ORDER BY x.txn_id), x."ProductId", x."Quantity", x."BatchId",
               false, b."BatchNumber", b."ExpiryDate", i."UnitValue", i."SerialNumbers", i."Notes", true, x."TransactionDate", NULL
        FROM (
            SELECT t."Id" AS txn_id, t."SourceDocumentId" AS "ReceiptId", t."ProductId", t."Quantity", t."BatchId", t."TransactionDate",
                   row_number() OVER (PARTITION BY t."SourceDocumentId", t."ProductId" ORDER BY t."Id") AS rn
            FROM inv."StockTransactions" t
            WHERE t."SourceDocumentType" = 'StockReceipt' AND t."TransactionType" = 1 AND t."ReversalOfTransactionId" IS NULL
        ) x
        JOIN inv."ProductBatches" b ON b."Id" = x."BatchId"
        LEFT JOIN (
            SELECT ri.*, row_number() OVER (PARTITION BY ri."ReceiptId", ri."ProductId" ORDER BY ri."Id") AS rn
            FROM inv."StockReceiptItems" ri
        ) i ON i."ReceiptId" = x."ReceiptId" AND i."ProductId" = x."ProductId" AND i.rn = x.rn;

        INSERT INTO inv."StockEntryItems" ("Id", "EntryId", "LineNo", "ProductId", "Quantity", "BatchId", "IsBatchOverridden", "BatchNumber",
            "ExpiryDate", "UnitValue", "SerialNumbers", "Notes", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT i."Id", i."ReceiptId", row_number() OVER (PARTITION BY i."ReceiptId" ORDER BY i."Id"), i."ProductId", i."Quantity", NULL, false,
               i."BatchNumber", i."ExpiryDate", i."UnitValue", i."SerialNumbers", i."Notes", i."IsActive", i."CreatedAtUtc", i."UpdatedAtUtc"
        FROM inv."StockReceiptItems" i
        WHERE NOT EXISTS (SELECT 1 FROM inv."StockTransactions" t
                          WHERE t."SourceDocumentType" = 'StockReceipt' AND t."SourceDocumentId" = i."ReceiptId" AND t."ReversalOfTransactionId" IS NULL);

        -- ---------------------------------------------------------------- distributions → Issue / Family (10); proof → Attachments
        INSERT INTO inv."StockEntries" ("Id", "Number", "EntryType", "Purpose", "Status", "PostingDate", "SourceWarehouseId", "FamilyId",
            "StockSource", "StockSourceSupplierId", "Notes", "CreatedByEmployeeId", "SubmittedByEmployeeId", "SubmittedAtUtc", "CancelledAtUtc",
            "CancelReason", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT d."Id", d."DistributionNumber", 2, 10, CASE d."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE 4 END, d."DistributionDate", d."WarehouseId",
               d."FamilyId", d."Source", CASE WHEN d."Source" = 1 THEN d."SourceSupplierId" END, d."Notes", d."IssuedByEmployeeId",
               CASE WHEN d."Status" <> 1 THEN d."IssuedByEmployeeId" END,
               CASE WHEN d."Status" <> 1 THEN coalesce(t.submitted_at, d."UpdatedAtUtc") END,
               CASE WHEN d."Status" = 3 THEN coalesce(t.cancelled_at, d."UpdatedAtUtc", d."CreatedAtUtc") END,
               d."CancelReason", d."IsActive", d."CreatedAtUtc", d."UpdatedAtUtc"
        FROM inv."Distributions" d
        LEFT JOIN inv2_doc_times t ON t.doc_type = 'Distribution' AND t.doc_id = d."Id";

        INSERT INTO inv."StockEntryItems" ("Id", "EntryId", "LineNo", "ProductId", "Quantity", "BatchId", "IsBatchOverridden", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT i."Id", i."DistributionId", row_number() OVER (PARTITION BY i."DistributionId" ORDER BY i."Id"), i."ProductId", i."Quantity", i."BatchId",
               i."IsBatchOverridden", i."IsActive", i."CreatedAtUtc", i."UpdatedAtUtc"
        FROM inv."DistributionItems" i;

        INSERT INTO inv."Attachments" ("Id", "OwnerType", "OwnerId", "Kind", "OriginalName", "RelativePath", "ContentType", "SizeBytes", "Sha256",
            "UploadedByEmployeeId", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT p."Id", 1, p."DistributionId", 1, p."OriginalName", p."RelativePath", p."ContentType", p."SizeBytes", p."Sha256", p."UploadedByEmployeeId",
               p."IsActive", p."CreatedAtUtc", p."UpdatedAtUtc"
        FROM inv."DistributionProofFiles" p;

        -- ---------------------------------------------------------------- returns → Receipt / FamilyReturn (3) or Issue / SupplierReturn (12)
        INSERT INTO inv."StockEntries" ("Id", "Number", "EntryType", "Purpose", "Status", "PostingDate", "SourceWarehouseId", "TargetWarehouseId",
            "SupplierId", "FamilyId", "SourceEntryId", "Reason", "Notes", "CreatedByEmployeeId", "SubmittedByEmployeeId", "SubmittedAtUtc",
            "CancelledByEmployeeId", "CancelledAtUtc", "CancelReason", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT r."Id", r."ReturnNumber",
               CASE r."Direction" WHEN 1 THEN 1 ELSE 2 END,
               CASE r."Direction" WHEN 1 THEN 3 ELSE 12 END,
               CASE r."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE 4 END,
               r."ReturnDate",
               CASE WHEN r."Direction" = 2 THEN r."WarehouseId" END,
               CASE WHEN r."Direction" = 1 THEN r."WarehouseId" END,
               CASE WHEN r."Direction" = 2 THEN r."SupplierId" END,
               CASE WHEN r."Direction" = 1 THEN r."FamilyId" END,
               CASE WHEN r."Direction" = 1 THEN r."SourceDistributionId" END,
               r."Reason", r."Notes", r."PerformedByEmployeeId", r."ConfirmedByEmployeeId",
               CASE WHEN r."Status" <> 1 THEN coalesce(t.submitted_at, r."UpdatedAtUtc") END,
               r."CancelledByEmployeeId",
               CASE WHEN r."Status" = 3 THEN coalesce(t.cancelled_at, r."UpdatedAtUtc", r."CreatedAtUtc") END,
               r."CancelReason", r."IsActive", r."CreatedAtUtc", r."UpdatedAtUtc"
        FROM inv."StockReturns" r
        LEFT JOIN inv2_doc_times t ON t.doc_type = 'StockReturn' AND t.doc_id = r."Id";

        INSERT INTO inv."StockEntryItems" ("Id", "EntryId", "LineNo", "ProductId", "Quantity", "BatchId", "IsBatchOverridden", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT i."Id", i."ReturnId", row_number() OVER (PARTITION BY i."ReturnId" ORDER BY i."Id"), i."ProductId", i."Quantity", i."BatchId", false,
               i."IsActive", i."CreatedAtUtc", i."UpdatedAtUtc"
        FROM inv."StockReturnItems" i;

        -- ---------------------------------------------------------------- transfers → Transfer (20): Dispatched → InTransit, Received → Submitted
        INSERT INTO inv."StockEntries" ("Id", "Number", "EntryType", "Purpose", "Status", "PostingDate", "SourceWarehouseId", "TargetWarehouseId",
            "Reason", "Notes", "SubmittedByEmployeeId", "SubmittedAtUtc", "ReceivedOn", "ReceivedByEmployeeId", "CancelledAtUtc", "CancelReason",
            "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT x."Id", x."TransferNumber", 3, 20,
               CASE x."Status" WHEN 1 THEN 1 WHEN 2 THEN 3 WHEN 3 THEN 2 ELSE 4 END,
               coalesce(x."DispatchDate", (x."CreatedAtUtc" AT TIME ZONE 'UTC' AT TIME ZONE 'Africa/Cairo')::date),
               x."SourceWarehouseId", x."DestinationWarehouseId", x."DiscrepancyReason", x."Notes", x."DispatchedByEmployeeId",
               CASE WHEN x."DispatchDate" IS NOT NULL THEN coalesce(t.submitted_at, x."UpdatedAtUtc") END,
               x."ReceiptDate", x."ReceivedByEmployeeId",
               CASE WHEN x."Status" = 4 THEN coalesce(t.cancelled_at, x."UpdatedAtUtc", x."CreatedAtUtc") END,
               NULL,
               x."IsActive", x."CreatedAtUtc", x."UpdatedAtUtc"
        FROM inv."StockTransfers" x
        LEFT JOIN inv2_doc_times t ON t.doc_type = 'StockTransfer' AND t.doc_id = x."Id";

        INSERT INTO inv."StockEntryItems" ("Id", "EntryId", "LineNo", "ProductId", "Quantity", "BatchId", "IsBatchOverridden", "ReceivedQuantity",
            "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT i."Id", i."TransferId", row_number() OVER (PARTITION BY i."TransferId" ORDER BY i."Id"), i."ProductId", i."DispatchedQuantity", i."BatchId",
               false, i."ReceivedQuantity", i."IsActive", i."CreatedAtUtc", i."UpdatedAtUtc"
        FROM inv."StockTransferItems" i;

        -- ---------------------------------------------------------------- kitchen issues → Issue / Kitchen (11)
        INSERT INTO inv."StockEntries" ("Id", "Number", "EntryType", "Purpose", "Status", "PostingDate", "SourceWarehouseId", "KitchenId",
            "KitchenRequestId", "CreatedByEmployeeId", "SubmittedByEmployeeId", "SubmittedAtUtc", "CancelledAtUtc", "CancelReason", "IsActive",
            "CreatedAtUtc", "UpdatedAtUtc")
        SELECT k."Id", k."Number", 2, 11, CASE k."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE 4 END,
               (coalesce(t.submitted_at, k."CreatedAtUtc") AT TIME ZONE 'UTC' AT TIME ZONE 'Africa/Cairo')::date,
               k."WarehouseId", k."KitchenId", k."RequestId", k."IssuedByEmployeeId",
               CASE WHEN k."Status" = 2 THEN k."IssuedByEmployeeId" END,
               CASE WHEN k."Status" = 2 THEN coalesce(t.submitted_at, k."UpdatedAtUtc") END,
               CASE WHEN k."Status" = 3 THEN coalesce(k."UpdatedAtUtc", k."CreatedAtUtc") END,
               k."CancelReason", k."IsActive", k."CreatedAtUtc", k."UpdatedAtUtc"
        FROM inv."KitchenIssues" k
        LEFT JOIN inv2_doc_times t ON t.doc_type = 'KitchenIssue' AND t.doc_id = k."Id";

        INSERT INTO inv."StockEntryItems" ("Id", "EntryId", "LineNo", "ProductId", "Quantity", "BatchId", "IsBatchOverridden", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT i."Id", i."IssueId", row_number() OVER (PARTITION BY i."IssueId" ORDER BY i."Id"), i."ProductId", i."Quantity", i."BatchId",
               i."IsBatchOverridden", i."IsActive", i."CreatedAtUtc", i."UpdatedAtUtc"
        FROM inv."KitchenIssueItems" i;

        -- ---------------------------------------------------------------- kitchen return receipts → Receipt / KitchenReturn (4)
        INSERT INTO inv."StockEntries" ("Id", "Number", "EntryType", "Purpose", "Status", "PostingDate", "TargetWarehouseId", "KitchenId",
            "ExternalRefType", "ExternalRefId", "ExternalRefNumber", "ReferenceNumber", "Reason", "SubmittedAtUtc", "ReceivedOn", "IsActive",
            "CreatedAtUtc", "UpdatedAtUtc")
        SELECT k."Id", k."Number", 1, 4, CASE k."Status" WHEN 1 THEN 1 ELSE 2 END,
               (k."CreatedAtUtc" AT TIME ZONE 'UTC' AT TIME ZONE 'Africa/Cairo')::date,
               k."WarehouseId", k."KitchenId", 'KitchenMaterialReturn', k."SourceReturnId", k."SourceReturnNumber", k."SourceReturnNumber",
               k."DiscrepancyReason",
               CASE WHEN k."Status" = 2 THEN coalesce(t.submitted_at, k."UpdatedAtUtc") END,
               CASE WHEN k."Status" = 2 THEN (coalesce(t.submitted_at, k."UpdatedAtUtc") AT TIME ZONE 'UTC' AT TIME ZONE 'Africa/Cairo')::date END,
               k."IsActive", k."CreatedAtUtc", k."UpdatedAtUtc"
        FROM inv."KitchenReturnReceipts" k
        LEFT JOIN inv2_doc_times t ON t.doc_type = 'KitchenReturnReceipt' AND t.doc_id = k."Id";

        INSERT INTO inv."StockEntryItems" ("Id", "EntryId", "LineNo", "ProductId", "Quantity", "BatchId", "IsBatchOverridden", "ReceivedQuantity",
            "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT i."Id", i."ReceiptId", row_number() OVER (PARTITION BY i."ReceiptId" ORDER BY i."Id"), i."ProductId", i."ReturnedQty", i."SourceBatchId",
               false, i."ReceivedQty", i."IsActive", i."CreatedAtUtc", i."UpdatedAtUtc"
        FROM inv."KitchenReturnReceiptItems" i;

        -- ---------------------------------------------------------------- adjustments → StockCounts (P5; reasons 1..7 equal, S1-5)
        INSERT INTO inv."StockCounts" ("Id", "Number", "WarehouseId", "CountDate", "IsOpening", "Reason", "ReasonText", "Status", "CreatedByEmployeeId",
            "SubmittedByEmployeeId", "SubmittedAtUtc", "CancelledAtUtc", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
        SELECT a."Id", a."AdjustmentNumber", a."WarehouseId", a."AdjustmentDate", false, a."Reason", a."ReasonText",
               CASE a."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE 3 END,
               a."CreatedByEmployeeId", a."ConfirmedByEmployeeId",
               CASE WHEN a."Status" = 2 THEN coalesce(t.submitted_at, a."UpdatedAtUtc") END,
               CASE WHEN a."Status" = 3 THEN coalesce(a."UpdatedAtUtc", a."CreatedAtUtc") END,
               a."IsActive", a."CreatedAtUtc", a."UpdatedAtUtc"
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
            -- one new row per old document, per old status
            SELECT count(*) INTO n FROM (
                SELECT r."Status" AS s, count(*) FROM inv."StockReceipts" r GROUP BY 1
                EXCEPT SELECT CASE e."Status" WHEN 4 THEN 3 ELSE e."Status" END, count(*) FROM inv."StockEntries" e JOIN inv."StockReceipts" r ON r."Id" = e."Id" GROUP BY 1) d;
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: receipts do not map one to one per status'; END IF;
            SELECT count(*) INTO n FROM (
                SELECT d."Status" AS s, count(*) FROM inv."Distributions" d GROUP BY 1
                EXCEPT SELECT CASE e."Status" WHEN 4 THEN 3 ELSE e."Status" END, count(*) FROM inv."StockEntries" e JOIN inv."Distributions" d ON d."Id" = e."Id" GROUP BY 1) x;
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: distributions do not map one to one per status'; END IF;
            SELECT count(*) INTO n FROM (
                SELECT r."Status" AS s, count(*) FROM inv."StockReturns" r GROUP BY 1
                EXCEPT SELECT CASE e."Status" WHEN 4 THEN 3 ELSE e."Status" END, count(*) FROM inv."StockEntries" e JOIN inv."StockReturns" r ON r."Id" = e."Id" GROUP BY 1) x;
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: returns do not map one to one per status'; END IF;
            SELECT count(*) INTO n FROM (
                SELECT x."Status" AS s, count(*) FROM inv."StockTransfers" x GROUP BY 1
                EXCEPT SELECT CASE e."Status" WHEN 1 THEN 1 WHEN 3 THEN 2 WHEN 2 THEN 3 ELSE 4 END, count(*) FROM inv."StockEntries" e JOIN inv."StockTransfers" x ON x."Id" = e."Id" GROUP BY 1) y;
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: transfers do not map one to one per status'; END IF;
            SELECT count(*) INTO n FROM (
                SELECT k."Status" AS s, count(*) FROM inv."KitchenIssues" k GROUP BY 1
                EXCEPT SELECT CASE e."Status" WHEN 4 THEN 3 ELSE e."Status" END, count(*) FROM inv."StockEntries" e JOIN inv."KitchenIssues" k ON k."Id" = e."Id" GROUP BY 1) x;
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: kitchen issues do not map one to one per status'; END IF;
            SELECT count(*) INTO n FROM (
                SELECT k."Status" AS s, count(*) FROM inv."KitchenReturnReceipts" k GROUP BY 1
                EXCEPT SELECT e."Status", count(*) FROM inv."StockEntries" e JOIN inv."KitchenReturnReceipts" k ON k."Id" = e."Id" GROUP BY 1) x;
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: kitchen return receipts do not map one to one per status'; END IF;
            SELECT count(*) INTO n FROM (
                SELECT a."Status" AS s, count(*) FROM inv."StockAdjustments" a GROUP BY 1
                EXCEPT SELECT c."Status", count(*) FROM inv."StockCounts" c JOIN inv."StockAdjustments" a ON a."Id" = c."Id" GROUP BY 1) x;
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: adjustments do not map one to one per status'; END IF;
            -- a confirmed receipt's lines carry exactly its ledger quantity, per product and batch
            SELECT count(*) INTO n FROM (
                SELECT t."SourceDocumentId", t."ProductId", t."BatchId", sum(t."Quantity") q FROM inv."StockTransactions" t
                JOIN inv."StockReceipts" r ON r."Id" = t."SourceDocumentId"
                WHERE t."SourceDocumentType" = 'StockEntry' AND t."TransactionType" = 1 AND t."ReversalOfTransactionId" IS NULL GROUP BY 1, 2, 3
                EXCEPT SELECT i."EntryId", i."ProductId", i."BatchId", sum(i."Quantity") FROM inv."StockEntryItems" i
                JOIN inv."StockReceipts" r ON r."Id" = i."EntryId" WHERE i."BatchId" IS NOT NULL GROUP BY 1, 2, 3) x;
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5: % receipt line groups disagree with the ledger', n; END IF;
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
            -- a migrated document whose status no longer equals its old status was changed after the migration
            SELECT count(*) INTO n FROM inv."StockEntries" e
            LEFT JOIN inv_legacy."StockReceipts" r ON r."Id" = e."Id"
            LEFT JOIN inv_legacy."Distributions" d ON d."Id" = e."Id"
            LEFT JOIN inv_legacy."StockReturns" s ON s."Id" = e."Id"
            LEFT JOIN inv_legacy."StockTransfers" x ON x."Id" = e."Id"
            LEFT JOIN inv_legacy."KitchenIssues" k ON k."Id" = e."Id"
            LEFT JOIN inv_legacy."KitchenReturnReceipts" q ON q."Id" = e."Id"
            WHERE coalesce(r."Id", d."Id", s."Id", x."Id", k."Id", q."Id") IS NOT NULL
              AND (e."IsActive" <> coalesce(r."IsActive", d."IsActive", s."IsActive", x."IsActive", k."IsActive", q."IsActive")
                OR e."Status" <> CASE
                    WHEN r."Id" IS NOT NULL THEN CASE r."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE 4 END
                    WHEN d."Id" IS NOT NULL THEN CASE d."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE 4 END
                    WHEN s."Id" IS NOT NULL THEN CASE s."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE 4 END
                    WHEN x."Id" IS NOT NULL THEN CASE x."Status" WHEN 1 THEN 1 WHEN 2 THEN 3 WHEN 3 THEN 2 ELSE 4 END
                    WHEN k."Id" IS NOT NULL THEN CASE k."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE 4 END
                    ELSE CASE q."Status" WHEN 1 THEN 1 ELSE 2 END END);
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5 Down: % migrated entries changed after the migration - restore the pre-S5 dump instead', n; END IF;
            SELECT count(*) INTO n FROM inv."StockCounts" c JOIN inv_legacy."StockAdjustments" a ON a."Id" = c."Id"
            WHERE c."IsActive" <> a."IsActive" OR c."Status" <> CASE a."Status" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE 3 END;
            IF n <> 0 THEN RAISE EXCEPTION 'INV2-S5 Down: % migrated counts changed after the migration - restore the pre-S5 dump instead', n; END IF;
            -- a new entry that points at a migrated one (a family return on a migrated issue, an amendment) would be orphaned
            SELECT count(*) INTO n FROM inv."StockEntries" e
            WHERE (e."SourceEntryId" IS NOT NULL OR e."AmendedFromId" IS NOT NULL)
              AND NOT EXISTS (SELECT 1 FROM inv_legacy."StockReceipts" WHERE "Id" = e."Id") AND NOT EXISTS (SELECT 1 FROM inv_legacy."Distributions" WHERE "Id" = e."Id")
              AND NOT EXISTS (SELECT 1 FROM inv_legacy."StockReturns" WHERE "Id" = e."Id") AND NOT EXISTS (SELECT 1 FROM inv_legacy."StockTransfers" WHERE "Id" = e."Id")
              AND NOT EXISTS (SELECT 1 FROM inv_legacy."KitchenIssues" WHERE "Id" = e."Id") AND NOT EXISTS (SELECT 1 FROM inv_legacy."KitchenReturnReceipts" WHERE "Id" = e."Id")
              AND (e."SourceEntryId" IN (SELECT "Id" FROM inv_legacy."Distributions") OR e."AmendedFromId" IN (
                    SELECT "Id" FROM inv_legacy."StockReceipts" UNION ALL SELECT "Id" FROM inv_legacy."Distributions" UNION ALL SELECT "Id" FROM inv_legacy."StockReturns"
                    UNION ALL SELECT "Id" FROM inv_legacy."StockTransfers" UNION ALL SELECT "Id" FROM inv_legacy."KitchenIssues"));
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
