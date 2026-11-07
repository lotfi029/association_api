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
