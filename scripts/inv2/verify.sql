-- INV2 structural checks (any failure raises; psql ON_ERROR_STOP makes verify.sh fail).
-- S0: the ledger immutability triggers exist and are enabled; every ledger row's source resolves to a document.
-- S5 extends this file with the old → new row mapping checks.
DO $$
DECLARE n int;
BEGIN
  SELECT count(*) INTO n FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid JOIN pg_namespace s ON s.oid = c.relnamespace
   WHERE s.nspname = 'inv' AND c.relname = 'StockTransactions' AND NOT t.tgisinternal AND t.tgenabled = 'O';
  IF n < 2 THEN RAISE EXCEPTION 'inv.StockTransactions: expected >= 2 enabled immutability triggers, found %', n; END IF;

  SELECT count(*) INTO n FROM inv."StockTransactions" x WHERE x."SourceDocumentType" IN ('StockEntry','StockCount')
     AND NOT EXISTS (SELECT 1 FROM inv."StockEntries" e WHERE e."Id" = x."SourceDocumentId")
     AND NOT EXISTS (SELECT 1 FROM inv."StockCounts" k WHERE k."Id" = x."SourceDocumentId");
  IF n > 0 THEN RAISE EXCEPTION '% ledger rows of type StockEntry/StockCount do not resolve', n; END IF;
  RAISE NOTICE 'verify.sql: triggers enabled, ledger sources resolve';
EXCEPTION WHEN undefined_table THEN
  RAISE NOTICE 'verify.sql: StockEntries/StockCounts not present yet (before S1) - trigger check passed';
END $$;

-- S5: once the old tables are in inv_legacy, every old document has its new row (same id) and no ledger row names an old type.
DO $$
DECLARE n int;
BEGIN
  IF to_regclass('inv_legacy."StockReceipts"') IS NULL THEN
    RAISE NOTICE 'verify.sql: inv_legacy not present (before S5) - mapping check skipped';
    RETURN;
  END IF;
  SELECT count(*) INTO n FROM (
    SELECT "Id" FROM inv_legacy."StockReceipts" UNION ALL SELECT "Id" FROM inv_legacy."Distributions"
    UNION ALL SELECT "Id" FROM inv_legacy."StockReturns" UNION ALL SELECT "Id" FROM inv_legacy."StockTransfers"
    UNION ALL SELECT "Id" FROM inv_legacy."KitchenIssues" UNION ALL SELECT "Id" FROM inv_legacy."KitchenReturnReceipts") o
  WHERE NOT EXISTS (SELECT 1 FROM inv."StockEntries" e WHERE e."Id" = o."Id");
  IF n > 0 THEN RAISE EXCEPTION '% old documents have no stock entry', n; END IF;
  SELECT count(*) INTO n FROM inv_legacy."StockAdjustments" a WHERE NOT EXISTS (SELECT 1 FROM inv."StockCounts" c WHERE c."Id" = a."Id");
  IF n > 0 THEN RAISE EXCEPTION '% old adjustments have no stock count', n; END IF;
  SELECT count(*) INTO n FROM inv."StockTransactions"
  WHERE "SourceDocumentType" IN ('StockReceipt','Distribution','StockReturn','StockTransfer','StockAdjustment','KitchenIssue','KitchenReturnReceipt');
  IF n > 0 THEN RAISE EXCEPTION '% ledger rows still name an old document type', n; END IF;
  RAISE NOTICE 'verify.sql: S5 mapping complete (every old document has its new row; no old ledger type)';
END $$;
