-- Retired (association_docs#225): Finance keeps no party ledger any more, so there is nothing left to compare. Always 0 rows.
-- The file stays because the server's own copy of checks.sh, copied before that, still runs it and stops the deploy when it
-- is missing. Delete it once /opt/ams/checks.sh is the new one.
SELECT 1 WHERE false;
