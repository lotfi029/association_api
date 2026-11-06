-- INV2-S0 baseline (plan S0 step 5, run-prompt procedure b). Output: one "key|value" line per metric, stable order.
-- Run before and after every INV2 migration; scripts/inv2/verify.sql checks the invariants after S5.
-- Invariants (must never change): stock.*, ledger.sum.*, ledger.rows, ledger.quantity.*.
\pset format unaligned
\pset tuples_only on
\pset fieldsep '|'
SELECT 'stock.rows', count(*)::text FROM inv."Stock";
SELECT 'stock.md5', md5(coalesce(string_agg("ProductId"||','||"WarehouseId"||','||"BatchId"||','||"Quantity"::text, ';' ORDER BY "ProductId","WarehouseId","BatchId"), '')) FROM inv."Stock";
SELECT 'stock.total', coalesce(sum("Quantity"),0)::text FROM inv."Stock";
SELECT 'ledger.rows', count(*)::text FROM inv."StockTransactions";
SELECT 'ledger.sum.md5', md5(coalesce(string_agg(k, ';' ORDER BY k), '')) FROM (
  SELECT "ProductId"||','||"WarehouseId"||','||sum("Quantity")::text AS k FROM inv."StockTransactions" GROUP BY "ProductId","WarehouseId") s;
SELECT 'ledger.quantity.md5', md5(coalesce(string_agg("Id"||','||"ProductId"||','||"WarehouseId"||','||"BatchId"||','||"Quantity"::text||','||"TransactionType"::text||','||"SourceDocumentId", ';' ORDER BY "Id"), '')) FROM inv."StockTransactions";
SELECT 'ledger.type.'||"SourceDocumentType", count(*)::text FROM inv."StockTransactions" GROUP BY "SourceDocumentType" ORDER BY 1;
SELECT 'products.batchTracked', count(*) FILTER (WHERE "IsBatchTracked")::text || '/' || count(*)::text FROM inv."Products";
SELECT 'batches.rows', count(*)::text FROM inv."ProductBatches";
SELECT 'lendableUnits.rows', count(*)::text FROM inv."LendableUnits";
