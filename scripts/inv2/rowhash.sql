-- INV2-S5: row-level hashes (every column, SourceDocumentType included) of the tables the S5 migration touches.
-- Up then Down must give identical output (owner A4). Run on a database where the old tables are in inv.
SELECT 'ledger', md5(string_agg(t::text, '|' ORDER BY t."Id")) FROM inv."StockTransactions" t
UNION ALL SELECT 'stock', md5(string_agg(s::text, '|' ORDER BY s."ProductId", s."WarehouseId", s."BatchId")) FROM inv."Stock" s
UNION ALL SELECT 'entries', md5(coalesce(string_agg(e::text, '|' ORDER BY e."Id"), '')) FROM inv."StockEntries" e
UNION ALL SELECT 'counts', md5(coalesce(string_agg(c::text, '|' ORDER BY c."Id"), '')) FROM inv."StockCounts" c
UNION ALL SELECT 'batches', md5(string_agg(b::text, '|' ORDER BY b."Id")) FROM inv."ProductBatches" b
UNION ALL SELECT 'units', md5(coalesce(string_agg(u::text, '|' ORDER BY u."Id"), '')) FROM inv."LendableUnits" u
UNION ALL SELECT 'receipts', md5(string_agg(r::text, '|' ORDER BY r."Id")) FROM inv."StockReceipts" r
UNION ALL SELECT 'attachments', md5(coalesce(string_agg(a::text, '|' ORDER BY a."Id"), '')) FROM inv."Attachments" a;
