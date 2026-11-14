-- KV2 release step 3: the kitchen rows in production before KV2Reset (read-only).
SELECT format('%I.%I', n.nspname, c.relname) AS "table",
       (xpath('/row/c/text()', query_to_xml(format('select count(*) as c from %I.%I', n.nspname, c.relname), false, true, '')))[1]::text::bigint AS "rows"
FROM pg_class c
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'kit' AND c.relkind = 'r'
ORDER BY 1;
