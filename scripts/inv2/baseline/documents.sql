-- INV2-S0: old document counts per table and status (valid until S5 moves the tables to inv_legacy; after S5 run it
-- with  -v schema=inv_legacy ). Output "key|value".
\pset format unaligned
\pset tuples_only on
\pset fieldsep '|'
\if :{?schema}
\else
\set schema inv
\endif
SELECT 'doc.StockReceipts.'||"Status", count(*)::text FROM :"schema"."StockReceipts" GROUP BY 1 ORDER BY 1;
SELECT 'doc.Distributions.'||"Status", count(*)::text FROM :"schema"."Distributions" GROUP BY 1 ORDER BY 1;
SELECT 'doc.StockReturns.'||"Direction"||'.'||"Status", count(*)::text FROM :"schema"."StockReturns" GROUP BY 1 ORDER BY 1;
SELECT 'doc.StockTransfers.'||"Status", count(*)::text FROM :"schema"."StockTransfers" GROUP BY 1 ORDER BY 1;
SELECT 'doc.StockAdjustments.'||"Status", count(*)::text FROM :"schema"."StockAdjustments" GROUP BY 1 ORDER BY 1;
SELECT 'doc.KitchenIssues.'||"Status", count(*)::text FROM :"schema"."KitchenIssues" GROUP BY 1 ORDER BY 1;
SELECT 'doc.KitchenReturnReceipts.'||"Status", count(*)::text FROM :"schema"."KitchenReturnReceipts" GROUP BY 1 ORDER BY 1;
SELECT 'doc.DistributionProofFiles', count(*)::text FROM :"schema"."DistributionProofFiles";
SELECT 'items.'||t, c::text FROM (
  SELECT 'StockReceiptItems' t, count(*) c FROM :"schema"."StockReceiptItems" UNION ALL
  SELECT 'DistributionItems', count(*) FROM :"schema"."DistributionItems" UNION ALL
  SELECT 'StockReturnItems', count(*) FROM :"schema"."StockReturnItems" UNION ALL
  SELECT 'StockTransferItems', count(*) FROM :"schema"."StockTransferItems" UNION ALL
  SELECT 'StockAdjustmentItems', count(*) FROM :"schema"."StockAdjustmentItems" UNION ALL
  SELECT 'KitchenIssueItems', count(*) FROM :"schema"."KitchenIssueItems" UNION ALL
  SELECT 'KitchenReturnReceiptItems', count(*) FROM :"schema"."KitchenReturnReceiptItems") x ORDER BY 1;
