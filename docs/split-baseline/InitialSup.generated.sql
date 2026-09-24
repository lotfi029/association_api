CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'sup') THEN
        CREATE SCHEMA sup;
    END IF;
END $EF$;

CREATE TABLE sup."Suppliers" (
    "Id" uuid NOT NULL,
    "NameAr" character varying(150) COLLATE ar_eg_icu NOT NULL,
    "NameEn" character varying(150),
    "SupplierType" smallint NOT NULL,
    "Phone" character varying(30),
    "Email" character varying(200),
    "Address" character varying(300),
    "ContactPerson" character varying(150),
    "TaxNumber" character varying(50),
    "Notes" character varying(500),
    "IsActive" boolean NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    "UpdatedAtUtc" timestamp with time zone,
    CONSTRAINT "PK_Suppliers" PRIMARY KEY ("Id")
);

CREATE TABLE sup."SupplierProducts" (
    "Id" uuid NOT NULL,
    "SupplierId" uuid NOT NULL,
    "ProductId" uuid NOT NULL,
    "SupplierSku" character varying(50),
    "LastKnownUnitValue" numeric(18,2),
    "IsPreferred" boolean NOT NULL,
    "Notes" character varying(500),
    "IsActive" boolean NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    "UpdatedAtUtc" timestamp with time zone,
    CONSTRAINT "PK_SupplierProducts" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_SupplierProducts_Suppliers_SupplierId" FOREIGN KEY ("SupplierId") REFERENCES sup."Suppliers" ("Id") ON DELETE RESTRICT
);

CREATE UNIQUE INDEX "IX_SupplierProducts_ProductId" ON sup."SupplierProducts" ("ProductId") WHERE "IsPreferred" AND "IsActive";

CREATE UNIQUE INDEX "IX_SupplierProducts_SupplierId_ProductId" ON sup."SupplierProducts" ("SupplierId", "ProductId") WHERE "IsActive";

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20260924123315_InitialSup', '10.0.11');

COMMIT;

