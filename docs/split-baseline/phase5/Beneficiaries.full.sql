CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924130655_InitialBen') THEN
        IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'ben') THEN
            CREATE SCHEMA ben;
        END IF;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924130655_InitialBen') THEN
    ALTER TABLE inv."SocialStatuses" SET SCHEMA ben;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924130655_InitialBen') THEN
    ALTER TABLE inv."CaseTypes" SET SCHEMA ben;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924130655_InitialBen') THEN
    ALTER TABLE inv."Beneficiaries" SET SCHEMA ben;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924130655_InitialBen') THEN
    ALTER TABLE inv."BeneficiaryNeeds" SET SCHEMA ben;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924130655_InitialBen') THEN
    ALTER SEQUENCE inv.ben_number_seq SET SCHEMA ben;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924130655_InitialBen') THEN
    ALTER TABLE ben."BeneficiaryNeeds" DROP CONSTRAINT "FK_BeneficiaryNeeds_Products_ProductId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924130655_InitialBen') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260924130655_InitialBen', '10.0.11');
    END IF;
END $EF$;
COMMIT;

