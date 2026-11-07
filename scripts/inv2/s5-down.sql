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
