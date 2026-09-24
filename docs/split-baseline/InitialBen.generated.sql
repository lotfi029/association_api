CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'ben') THEN
        CREATE SCHEMA ben;
    END IF;
END $EF$;

CREATE TABLE ben."CaseTypes" (
    "Id" uuid NOT NULL,
    "NameAr" character varying(150) COLLATE ar_eg_icu NOT NULL,
    "NameEn" character varying(150),
    "IsActive" boolean NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    "UpdatedAtUtc" timestamp with time zone,
    CONSTRAINT "PK_CaseTypes" PRIMARY KEY ("Id")
);

CREATE TABLE ben."SocialStatuses" (
    "Id" uuid NOT NULL,
    "NameAr" character varying(150) COLLATE ar_eg_icu NOT NULL,
    "NameEn" character varying(150),
    "IsActive" boolean NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    "UpdatedAtUtc" timestamp with time zone,
    CONSTRAINT "PK_SocialStatuses" PRIMARY KEY ("Id")
);

CREATE TABLE ben."Beneficiaries" (
    "Id" uuid NOT NULL,
    "BeneficiaryNumber" character varying(20) NOT NULL,
    "FullNameAr" character varying(150) COLLATE ar_eg_icu NOT NULL,
    "FullNameEn" character varying(150),
    "NationalId" character varying(30),
    "DateOfBirth" date,
    "Phone" character varying(30),
    "SocialStatusId" uuid NOT NULL,
    "CaseTypeId" uuid NOT NULL,
    "HouseholdSize" integer,
    "Address" character varying(300),
    "Notes" character varying(500),
    "RegisteredOn" date NOT NULL,
    "IsActive" boolean NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    "UpdatedAtUtc" timestamp with time zone,
    CONSTRAINT "PK_Beneficiaries" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_Beneficiaries_CaseTypes_CaseTypeId" FOREIGN KEY ("CaseTypeId") REFERENCES ben."CaseTypes" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_Beneficiaries_SocialStatuses_SocialStatusId" FOREIGN KEY ("SocialStatusId") REFERENCES ben."SocialStatuses" ("Id") ON DELETE RESTRICT
);

CREATE TABLE ben."BeneficiaryNeeds" (
    "Id" uuid NOT NULL,
    "BeneficiaryId" uuid NOT NULL,
    "ProductId" uuid NOT NULL,
    "RequiredQuantity" numeric(18,3) NOT NULL,
    "Frequency" smallint NOT NULL,
    "StartDate" date NOT NULL,
    "EndDate" date,
    "Status" smallint NOT NULL,
    "Notes" character varying(500),
    "CancellationReason" character varying(500),
    "IsActive" boolean NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    "UpdatedAtUtc" timestamp with time zone,
    CONSTRAINT "PK_BeneficiaryNeeds" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_BeneficiaryNeeds_Beneficiaries_BeneficiaryId" FOREIGN KEY ("BeneficiaryId") REFERENCES ben."Beneficiaries" ("Id") ON DELETE RESTRICT
);

CREATE INDEX "IX_Beneficiaries_CaseTypeId" ON ben."Beneficiaries" ("CaseTypeId");

CREATE INDEX "IX_Beneficiaries_NationalId_Search" ON ben."Beneficiaries" ("NationalId");

CREATE INDEX "IX_Beneficiaries_SocialStatusId" ON ben."Beneficiaries" ("SocialStatusId");

CREATE UNIQUE INDEX "UX_Beneficiaries_NationalId" ON ben."Beneficiaries" ("NationalId") WHERE "NationalId" IS NOT NULL AND "IsActive";

CREATE UNIQUE INDEX "UX_Beneficiaries_Number" ON ben."Beneficiaries" ("BeneficiaryNumber");

CREATE INDEX "IX_BeneficiaryNeeds_BeneficiaryId_ProductId" ON ben."BeneficiaryNeeds" ("BeneficiaryId", "ProductId");

CREATE INDEX "IX_BeneficiaryNeeds_ProductId" ON ben."BeneficiaryNeeds" ("ProductId");

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20260924130655_InitialBen', '10.0.11');

COMMIT;

