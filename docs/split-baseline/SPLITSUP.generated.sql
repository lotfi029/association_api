START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924123134_SPLITSUP') THEN
    ALTER TABLE inv."ProductBatches" DROP CONSTRAINT "FK_ProductBatches_Suppliers_SupplierId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924123134_SPLITSUP') THEN
    ALTER TABLE inv."StockReceipts" DROP CONSTRAINT "FK_StockReceipts_Suppliers_SupplierId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924123134_SPLITSUP') THEN
    ALTER TABLE inv."StockReturns" DROP CONSTRAINT "FK_StockReturns_Suppliers_SupplierId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924123134_SPLITSUP') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260924123134_SPLITSUP', '10.0.11');
    END IF;
END $EF$;
COMMIT;

