-- DEPLOY-API: privileges for ams_app on what the migrations created. Idempotent: run after every migration pass.
--
-- Every application schema (each module's: shared, hr, inv, sup, ben, kit, fin - and any later one) gets USAGE, row DML
-- on its tables, sequence use (nextval for document numbers) and function EXECUTE. Not granted: TRUNCATE, REFERENCES,
-- TRIGGER, CREATE on any schema, ownership of anything. public holds only __EFMigrationsHistory and the ar_eg_icu
-- collation (collations need no grant); the app never reads the history table.
DO $grants$
DECLARE s text;
BEGIN
    FOR s IN
        SELECT nspname FROM pg_namespace
        WHERE nspname NOT IN ('public', 'information_schema') AND nspname NOT LIKE 'pg\_%'
        ORDER BY nspname
    LOOP
        EXECUTE format('GRANT USAGE ON SCHEMA %I TO ams_app', s);
        EXECUTE format('REVOKE CREATE ON SCHEMA %I FROM ams_app', s);
        EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA %I TO ams_app', s);
        EXECUTE format('GRANT USAGE, SELECT, UPDATE ON ALL SEQUENCES IN SCHEMA %I TO ams_app', s);
        EXECUTE format('GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA %I TO ams_app', s);
    END LOOP;
END
$grants$;

-- INV2-S5 (review M-9): inv_legacy holds the nine old inventory documents, frozen history (D9) - the app may read it, never
-- write it. Guarded: the schema exists only after INV2_S5_MigrateDocuments.
DO $legacy$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = 'inv_legacy') THEN
        EXECUTE 'REVOKE INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA inv_legacy FROM ams_app';
    END IF;
END
$legacy$;

-- D1: the insert-only ledgers stay insert-only for the app role too. These are exactly the tables the migrations
-- REVOKE UPDATE, DELETE ... FROM PUBLIC (deploy/migrate/check-ledgers.sh fails CI if the two lists disagree). The
-- BEFORE UPDATE OR DELETE / BEFORE TRUNCATE triggers stay the guard for the owner; this makes the app role refused at
-- the privilege check first. No runtime path locks a ledger (no SELECT ... FOR UPDATE/SHARE on one - DEPLOY-API grep),
-- so none needs UPDATE kept.
REVOKE UPDATE, DELETE ON ben."FamilyExports" FROM ams_app;
-- NWF: the pre-NWF medical ids, recorded once and kept.
REVOKE UPDATE, DELETE ON ben."LegacySensitiveIds" FROM ams_app;
REVOKE UPDATE, DELETE ON fin."ContactLog" FROM ams_app;
-- association_docs#140: a loan's write-offs and their reversals.
REVOKE UPDATE, DELETE ON fin."LoanWriteOffs" FROM ams_app;
REVOKE UPDATE, DELETE ON fin."LoanWriteOffReversals" FROM ams_app;
REVOKE UPDATE, DELETE ON fin."MoneyLedger" FROM ams_app;
REVOKE UPDATE, DELETE ON fin."PartyLedger" FROM ams_app;
REVOKE UPDATE, DELETE ON fin."TransactionStatusHistory" FROM ams_app;
-- NWF N3: which needs an expense paid for (history).
REVOKE UPDATE, DELETE ON fin."TransactionNeeds" FROM ams_app;
-- The families a sponsorship order's expense paid (history).
REVOKE UPDATE, DELETE ON fin."TransactionFamilies" FROM ams_app;
-- SPN: the sponsorship engine history («سجل»).
REVOKE UPDATE, DELETE ON spn."Events" FROM ams_app;
-- INV3-P3: inv."StockLedgerEntries" replaces the dropped inv."StockTransactions".
REVOKE UPDATE, DELETE ON inv."StockLedgerEntries" FROM ams_app;
REVOKE UPDATE, DELETE ON inv."LendableUnitEvents" FROM ams_app;
REVOKE UPDATE, DELETE ON inv."LendingPeriodChanges" FROM ams_app;
-- NWF N2: which needs a purchase order bought for (history).
REVOKE UPDATE, DELETE ON inv."PurchaseOrderNeeds" FROM ams_app;
-- KV2-K2: kit."KitchenStockTransactions" is dropped (raw materials live only in the V3 ledger). The kitchen's insert-only
-- tables leave only through kit.purge_rows (SECURITY DEFINER, ADR-KV2-2); kit."DeletionLog" never leaves.
REVOKE UPDATE, DELETE ON kit."MealTransactions" FROM ams_app;
REVOKE UPDATE, DELETE ON kit."ProductionExtraStatusHistory" FROM ams_app;
REVOKE UPDATE, DELETE ON kit."ProductionLineStatusHistory" FROM ams_app;
REVOKE UPDATE, DELETE ON kit."DeletionLog" FROM ams_app;
GRANT EXECUTE ON FUNCTION kit.purge_rows(text, uuid[]) TO ams_app;

-- FAM-A5 (F4): ben."FamilyEvents" is insert-only EXCEPT for the guarded family delete (its trigger lets a DELETE through
-- only for the family named by the transaction-local setting ben.family_delete), so ams_app keeps DELETE and loses UPDATE
-- only - the migration's own REVOKE UPDATE ... FROM PUBLIC. check-ledgers.sh checks this "UPDATE only" list the same way.
REVOKE UPDATE ON ben."FamilyEvents" FROM ams_app;
