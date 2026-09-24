CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924123315_InitialSup') THEN
        IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'sup') THEN
            CREATE SCHEMA sup;
        END IF;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924123315_InitialSup') THEN
    ALTER TABLE inv."Suppliers" SET SCHEMA sup;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924123315_InitialSup') THEN
    ALTER TABLE inv."SupplierProducts" SET SCHEMA sup;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924123315_InitialSup') THEN
    ALTER TABLE sup."SupplierProducts" DROP CONSTRAINT "FK_SupplierProducts_Products_ProductId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924123315_InitialSup') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260924123315_InitialSup', '10.0.11');
    END IF;
END $EF$;
COMMIT;

