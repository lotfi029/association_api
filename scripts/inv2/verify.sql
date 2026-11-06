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
