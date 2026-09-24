CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
        IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'inv') THEN
            CREATE SCHEMA inv;
        END IF;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."CaseTypes" (
        "Id" uuid NOT NULL,
        "NameAr" character varying(150) NOT NULL,
        "NameEn" character varying(150),
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_CaseTypes" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."ContributionKinds" (
        "Id" uuid NOT NULL,
        "NameAr" character varying(150) NOT NULL,
        "NameEn" character varying(150),
        "RoutesToInventory" boolean NOT NULL,
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_ContributionKinds" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."ProductCategories" (
        "Id" uuid NOT NULL,
        "NameAr" character varying(150) NOT NULL,
        "NameEn" character varying(150),
        "ParentCategoryId" uuid,
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_ProductCategories" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_ProductCategories_ProductCategories_ParentCategoryId" FOREIGN KEY ("ParentCategoryId") REFERENCES inv."ProductCategories" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."SocialStatuses" (
        "Id" uuid NOT NULL,
        "NameAr" character varying(150) NOT NULL,
        "NameEn" character varying(150),
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_SocialStatuses" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."Suppliers" (
        "Id" uuid NOT NULL,
        "NameAr" character varying(150) NOT NULL,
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
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."UnitsOfMeasure" (
        "Id" uuid NOT NULL,
        "NameAr" character varying(150) NOT NULL,
        "NameEn" character varying(150),
        "Symbol" character varying(10),
        "AllowsFractions" boolean NOT NULL,
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_UnitsOfMeasure" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."Warehouses" (
        "Id" uuid NOT NULL,
        "Code" character varying(50) NOT NULL,
        "NameAr" character varying(150) NOT NULL,
        "NameEn" character varying(150),
        "WarehouseType" smallint NOT NULL,
        "Address" character varying(300),
        "Notes" character varying(500),
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_Warehouses" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."Beneficiaries" (
        "Id" uuid NOT NULL,
        "BeneficiaryNumber" character varying(20) NOT NULL,
        "FullNameAr" character varying(150) NOT NULL,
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
        CONSTRAINT "FK_Beneficiaries_CaseTypes_CaseTypeId" FOREIGN KEY ("CaseTypeId") REFERENCES inv."CaseTypes" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_Beneficiaries_SocialStatuses_SocialStatusId" FOREIGN KEY ("SocialStatusId") REFERENCES inv."SocialStatuses" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."Products" (
        "Id" uuid NOT NULL,
        "Sku" character varying(50) NOT NULL,
        "NameAr" character varying(150) NOT NULL,
        "NameEn" character varying(150),
        "CategoryId" uuid NOT NULL,
        "UnitOfMeasureId" uuid NOT NULL,
        "IsBatchTracked" boolean NOT NULL,
        "ShelfLifeDays" integer,
        "Description" character varying(500),
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_Products" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Products_ProductCategories_CategoryId" FOREIGN KEY ("CategoryId") REFERENCES inv."ProductCategories" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_Products_UnitsOfMeasure_UnitOfMeasureId" FOREIGN KEY ("UnitOfMeasureId") REFERENCES inv."UnitsOfMeasure" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."StockAdjustments" (
        "Id" uuid NOT NULL,
        "AdjustmentNumber" character varying(20) NOT NULL,
        "WarehouseId" uuid NOT NULL,
        "AdjustmentDate" date NOT NULL,
        "Status" smallint NOT NULL,
        "Reason" smallint NOT NULL,
        "ReasonText" character varying(500),
        "CreatedByEmployeeId" uuid NOT NULL,
        "ConfirmedByEmployeeId" uuid,
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_StockAdjustments" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_Adjustments_OtherRequiresText" CHECK ("Reason" <> 7 OR "ReasonText" IS NOT NULL),
        CONSTRAINT "FK_StockAdjustments_Warehouses_WarehouseId" FOREIGN KEY ("WarehouseId") REFERENCES inv."Warehouses" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."StockReceipts" (
        "Id" uuid NOT NULL,
        "ReceiptNumber" character varying(20) NOT NULL,
        "SupplierId" uuid NOT NULL,
        "WarehouseId" uuid NOT NULL,
        "ContributionKindId" uuid NOT NULL,
        "ReceiptDate" date NOT NULL,
        "ReferenceNumber" character varying(100),
        "Status" smallint NOT NULL,
        "ReceivedByEmployeeId" uuid NOT NULL,
        "CancelledByEmployeeId" uuid,
        "CancelReason" character varying(500),
        "Notes" character varying(500),
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_StockReceipts" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_StockReceipts_ContributionKinds_ContributionKindId" FOREIGN KEY ("ContributionKindId") REFERENCES inv."ContributionKinds" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockReceipts_Suppliers_SupplierId" FOREIGN KEY ("SupplierId") REFERENCES inv."Suppliers" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockReceipts_Warehouses_WarehouseId" FOREIGN KEY ("WarehouseId") REFERENCES inv."Warehouses" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."StockTransfers" (
        "Id" uuid NOT NULL,
        "TransferNumber" character varying(20) NOT NULL,
        "SourceWarehouseId" uuid NOT NULL,
        "DestinationWarehouseId" uuid NOT NULL,
        "Status" smallint NOT NULL,
        "DispatchDate" date,
        "DispatchedByEmployeeId" uuid,
        "ReceiptDate" date,
        "ReceivedByEmployeeId" uuid,
        "DiscrepancyReason" character varying(500),
        "Notes" character varying(500),
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_StockTransfers" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_Transfers_DifferentWarehouses" CHECK ("SourceWarehouseId" <> "DestinationWarehouseId"),
        CONSTRAINT "FK_Transfers_DestinationWarehouse" FOREIGN KEY ("DestinationWarehouseId") REFERENCES inv."Warehouses" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_Transfers_SourceWarehouse" FOREIGN KEY ("SourceWarehouseId") REFERENCES inv."Warehouses" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."WarehouseKeepers" (
        "WarehouseId" uuid NOT NULL,
        "EmployeeId" uuid NOT NULL,
        "AssignedOn" date NOT NULL,
        CONSTRAINT "PK_WarehouseKeepers" PRIMARY KEY ("WarehouseId", "EmployeeId"),
        CONSTRAINT "FK_WarehouseKeepers_Warehouses_WarehouseId" FOREIGN KEY ("WarehouseId") REFERENCES inv."Warehouses" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."Distributions" (
        "Id" uuid NOT NULL,
        "DistributionNumber" character varying(20) NOT NULL,
        "BeneficiaryId" uuid NOT NULL,
        "WarehouseId" uuid NOT NULL,
        "DistributionDate" date NOT NULL,
        "Status" smallint NOT NULL,
        "IssuedByEmployeeId" uuid NOT NULL,
        "ProofFileId" uuid,
        "EntitlementOverrideReason" character varying(500),
        "CancelReason" character varying(500),
        "Notes" character varying(500),
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_Distributions" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Distributions_Beneficiaries_BeneficiaryId" FOREIGN KEY ("BeneficiaryId") REFERENCES inv."Beneficiaries" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_Distributions_Warehouses_WarehouseId" FOREIGN KEY ("WarehouseId") REFERENCES inv."Warehouses" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."BeneficiaryNeeds" (
        "Id" uuid NOT NULL,
        "BeneficiaryId" uuid NOT NULL,
        "ProductId" uuid NOT NULL,
        "RequiredQuantity" numeric(18,3) NOT NULL,
        "Frequency" smallint NOT NULL,
        "StartDate" date NOT NULL,
        "EndDate" date,
        "Status" smallint NOT NULL,
        "Notes" character varying(500),
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_BeneficiaryNeeds" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_BeneficiaryNeeds_Beneficiaries_BeneficiaryId" FOREIGN KEY ("BeneficiaryId") REFERENCES inv."Beneficiaries" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_BeneficiaryNeeds_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES inv."Products" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."ProductStockLevels" (
        "ProductId" uuid NOT NULL,
        "WarehouseId" uuid NOT NULL,
        "MinimumQuantity" numeric(18,3) NOT NULL,
        "LowStockNotifiedAt" timestamp with time zone,
        CONSTRAINT "PK_ProductStockLevels" PRIMARY KEY ("ProductId", "WarehouseId"),
        CONSTRAINT "FK_ProductStockLevels_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES inv."Products" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_ProductStockLevels_Warehouses_WarehouseId" FOREIGN KEY ("WarehouseId") REFERENCES inv."Warehouses" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."SupplierProducts" (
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
        CONSTRAINT "FK_SupplierProducts_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES inv."Products" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_SupplierProducts_Suppliers_SupplierId" FOREIGN KEY ("SupplierId") REFERENCES inv."Suppliers" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."ProductBatches" (
        "Id" uuid NOT NULL,
        "ProductId" uuid NOT NULL,
        "BatchNumber" character varying(50) NOT NULL,
        "ExpiryDate" date,
        "ProductionDate" date,
        "SupplierId" uuid,
        "SourceReceiptId" uuid,
        "UnitValue" numeric(18,2),
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_ProductBatches" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_ProductBatches_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES inv."Products" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_ProductBatches_StockReceipts_SourceReceiptId" FOREIGN KEY ("SourceReceiptId") REFERENCES inv."StockReceipts" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_ProductBatches_Suppliers_SupplierId" FOREIGN KEY ("SupplierId") REFERENCES inv."Suppliers" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."StockReceiptItems" (
        "Id" uuid NOT NULL,
        "ReceiptId" uuid NOT NULL,
        "ProductId" uuid NOT NULL,
        "Quantity" numeric(18,3) NOT NULL,
        "BatchNumber" character varying(50),
        "ExpiryDate" date,
        "UnitValue" numeric(18,2),
        "Notes" character varying(500),
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_StockReceiptItems" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_StockReceiptItems_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES inv."Products" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockReceiptItems_StockReceipts_ReceiptId" FOREIGN KEY ("ReceiptId") REFERENCES inv."StockReceipts" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."StockReturns" (
        "Id" uuid NOT NULL,
        "ReturnNumber" character varying(20) NOT NULL,
        "Direction" smallint NOT NULL,
        "BeneficiaryId" uuid,
        "SupplierId" uuid,
        "WarehouseId" uuid NOT NULL,
        "ReturnDate" date NOT NULL,
        "Reason" character varying(500) NOT NULL,
        "Status" smallint NOT NULL,
        "PerformedByEmployeeId" uuid NOT NULL,
        "SourceDistributionId" uuid,
        "Notes" character varying(500),
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_StockReturns" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_Returns_DirectionParty" CHECK (("Direction" = 1 AND "BeneficiaryId" IS NOT NULL AND "SupplierId" IS NULL) OR ("Direction" = 2 AND "SupplierId" IS NOT NULL AND "BeneficiaryId" IS NULL)),
        CONSTRAINT "FK_StockReturns_Beneficiaries_BeneficiaryId" FOREIGN KEY ("BeneficiaryId") REFERENCES inv."Beneficiaries" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockReturns_Distributions_SourceDistributionId" FOREIGN KEY ("SourceDistributionId") REFERENCES inv."Distributions" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockReturns_Suppliers_SupplierId" FOREIGN KEY ("SupplierId") REFERENCES inv."Suppliers" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockReturns_Warehouses_WarehouseId" FOREIGN KEY ("WarehouseId") REFERENCES inv."Warehouses" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."DistributionItems" (
        "Id" uuid NOT NULL,
        "DistributionId" uuid NOT NULL,
        "ProductId" uuid NOT NULL,
        "BatchId" uuid NOT NULL,
        "Quantity" numeric(18,3) NOT NULL,
        "NeedId" uuid,
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_DistributionItems" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_DistributionItems_BeneficiaryNeeds_NeedId" FOREIGN KEY ("NeedId") REFERENCES inv."BeneficiaryNeeds" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_DistributionItems_Distributions_DistributionId" FOREIGN KEY ("DistributionId") REFERENCES inv."Distributions" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_DistributionItems_ProductBatches_BatchId" FOREIGN KEY ("BatchId") REFERENCES inv."ProductBatches" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_DistributionItems_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES inv."Products" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."Stock" (
        "ProductId" uuid NOT NULL,
        "WarehouseId" uuid NOT NULL,
        "BatchId" uuid NOT NULL,
        "Quantity" numeric(18,3) NOT NULL,
        CONSTRAINT "PK_Stock" PRIMARY KEY ("ProductId", "WarehouseId", "BatchId"),
        CONSTRAINT "CK_Stock_Quantity" CHECK ("Quantity" >= 0),
        CONSTRAINT "FK_Stock_ProductBatches_BatchId" FOREIGN KEY ("BatchId") REFERENCES inv."ProductBatches" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_Stock_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES inv."Products" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_Stock_Warehouses_WarehouseId" FOREIGN KEY ("WarehouseId") REFERENCES inv."Warehouses" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."StockAdjustmentItems" (
        "Id" uuid NOT NULL,
        "AdjustmentId" uuid NOT NULL,
        "ProductId" uuid NOT NULL,
        "BatchId" uuid NOT NULL,
        "SystemQuantity" numeric(18,3) NOT NULL,
        "CountedQuantity" numeric(18,3) NOT NULL,
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_StockAdjustmentItems" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_StockAdjustmentItems_ProductBatches_BatchId" FOREIGN KEY ("BatchId") REFERENCES inv."ProductBatches" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockAdjustmentItems_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES inv."Products" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockAdjustmentItems_StockAdjustments_AdjustmentId" FOREIGN KEY ("AdjustmentId") REFERENCES inv."StockAdjustments" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."StockTransactions" (
        "Id" uuid NOT NULL,
        "ProductId" uuid NOT NULL,
        "WarehouseId" uuid NOT NULL,
        "BatchId" uuid NOT NULL,
        "Quantity" numeric(18,3) NOT NULL,
        "TransactionType" smallint NOT NULL,
        "TransactionDate" timestamp with time zone NOT NULL,
        "SourceDocumentType" character varying(50) NOT NULL,
        "SourceDocumentId" uuid NOT NULL,
        "ReversalOfTransactionId" uuid,
        "EmployeeId" uuid NOT NULL,
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_StockTransactions" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_StockTransactions_ProductBatches_BatchId" FOREIGN KEY ("BatchId") REFERENCES inv."ProductBatches" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockTransactions_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES inv."Products" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockTransactions_StockTransactions_ReversalOfTransactionId" FOREIGN KEY ("ReversalOfTransactionId") REFERENCES inv."StockTransactions" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockTransactions_Warehouses_WarehouseId" FOREIGN KEY ("WarehouseId") REFERENCES inv."Warehouses" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."StockTransferItems" (
        "Id" uuid NOT NULL,
        "TransferId" uuid NOT NULL,
        "ProductId" uuid NOT NULL,
        "BatchId" uuid NOT NULL,
        "DispatchedQuantity" numeric(18,3) NOT NULL,
        "ReceivedQuantity" numeric(18,3),
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_StockTransferItems" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_StockTransferItems_ProductBatches_BatchId" FOREIGN KEY ("BatchId") REFERENCES inv."ProductBatches" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockTransferItems_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES inv."Products" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockTransferItems_StockTransfers_TransferId" FOREIGN KEY ("TransferId") REFERENCES inv."StockTransfers" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TABLE inv."StockReturnItems" (
        "Id" uuid NOT NULL,
        "ReturnId" uuid NOT NULL,
        "ProductId" uuid NOT NULL,
        "BatchId" uuid NOT NULL,
        "Quantity" numeric(18,3) NOT NULL,
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_StockReturnItems" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_StockReturnItems_ProductBatches_BatchId" FOREIGN KEY ("BatchId") REFERENCES inv."ProductBatches" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockReturnItems_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES inv."Products" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_StockReturnItems_StockReturns_ReturnId" FOREIGN KEY ("ReturnId") REFERENCES inv."StockReturns" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_Beneficiaries_CaseTypeId" ON inv."Beneficiaries" ("CaseTypeId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_Beneficiaries_NationalId_Search" ON inv."Beneficiaries" ("NationalId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_Beneficiaries_SocialStatusId" ON inv."Beneficiaries" ("SocialStatusId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE UNIQUE INDEX "UX_Beneficiaries_NationalId" ON inv."Beneficiaries" ("NationalId") WHERE "NationalId" IS NOT NULL AND "IsActive";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE UNIQUE INDEX "UX_Beneficiaries_Number" ON inv."Beneficiaries" ("BeneficiaryNumber");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_BeneficiaryNeeds_BeneficiaryId_ProductId" ON inv."BeneficiaryNeeds" ("BeneficiaryId", "ProductId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_BeneficiaryNeeds_ProductId" ON inv."BeneficiaryNeeds" ("ProductId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_DistributionItems_BatchId" ON inv."DistributionItems" ("BatchId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_DistributionItems_DistributionId" ON inv."DistributionItems" ("DistributionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_DistributionItems_NeedId" ON inv."DistributionItems" ("NeedId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_DistributionItems_ProductId" ON inv."DistributionItems" ("ProductId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_Distributions_BeneficiaryId" ON inv."Distributions" ("BeneficiaryId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE UNIQUE INDEX "IX_Distributions_DistributionNumber" ON inv."Distributions" ("DistributionNumber");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_Distributions_WarehouseId" ON inv."Distributions" ("WarehouseId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE UNIQUE INDEX "IX_ProductBatches_ProductId_BatchNumber" ON inv."ProductBatches" ("ProductId", "BatchNumber") WHERE "IsActive";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_ProductBatches_SourceReceiptId" ON inv."ProductBatches" ("SourceReceiptId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_ProductBatches_SupplierId" ON inv."ProductBatches" ("SupplierId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_ProductCategories_ParentCategoryId" ON inv."ProductCategories" ("ParentCategoryId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_Products_CategoryId" ON inv."Products" ("CategoryId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE UNIQUE INDEX "IX_Products_Sku" ON inv."Products" ("Sku");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_Products_UnitOfMeasureId" ON inv."Products" ("UnitOfMeasureId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_ProductStockLevels_WarehouseId" ON inv."ProductStockLevels" ("WarehouseId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_Stock_BatchId" ON inv."Stock" ("BatchId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_Stock_WarehouseId" ON inv."Stock" ("WarehouseId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockAdjustmentItems_AdjustmentId" ON inv."StockAdjustmentItems" ("AdjustmentId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockAdjustmentItems_BatchId" ON inv."StockAdjustmentItems" ("BatchId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockAdjustmentItems_ProductId" ON inv."StockAdjustmentItems" ("ProductId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE UNIQUE INDEX "IX_StockAdjustments_AdjustmentNumber" ON inv."StockAdjustments" ("AdjustmentNumber");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockAdjustments_WarehouseId" ON inv."StockAdjustments" ("WarehouseId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockReceiptItems_ProductId" ON inv."StockReceiptItems" ("ProductId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockReceiptItems_ReceiptId" ON inv."StockReceiptItems" ("ReceiptId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockReceipts_ContributionKindId" ON inv."StockReceipts" ("ContributionKindId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE UNIQUE INDEX "IX_StockReceipts_ReceiptNumber" ON inv."StockReceipts" ("ReceiptNumber");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockReceipts_SupplierId" ON inv."StockReceipts" ("SupplierId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockReceipts_WarehouseId" ON inv."StockReceipts" ("WarehouseId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockReturnItems_BatchId" ON inv."StockReturnItems" ("BatchId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockReturnItems_ProductId" ON inv."StockReturnItems" ("ProductId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockReturnItems_ReturnId" ON inv."StockReturnItems" ("ReturnId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockReturns_BeneficiaryId" ON inv."StockReturns" ("BeneficiaryId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE UNIQUE INDEX "IX_StockReturns_ReturnNumber" ON inv."StockReturns" ("ReturnNumber");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockReturns_SourceDistributionId" ON inv."StockReturns" ("SourceDistributionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockReturns_SupplierId" ON inv."StockReturns" ("SupplierId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockReturns_WarehouseId" ON inv."StockReturns" ("WarehouseId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockTransactions_BatchId" ON inv."StockTransactions" ("BatchId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockTransactions_ProductId_WarehouseId_BatchId" ON inv."StockTransactions" ("ProductId", "WarehouseId", "BatchId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockTransactions_ReversalOfTransactionId" ON inv."StockTransactions" ("ReversalOfTransactionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockTransactions_SourceDocumentType_SourceDocumentId" ON inv."StockTransactions" ("SourceDocumentType", "SourceDocumentId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockTransactions_WarehouseId" ON inv."StockTransactions" ("WarehouseId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockTransferItems_BatchId" ON inv."StockTransferItems" ("BatchId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockTransferItems_ProductId" ON inv."StockTransferItems" ("ProductId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockTransferItems_TransferId" ON inv."StockTransferItems" ("TransferId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockTransfers_DestinationWarehouseId" ON inv."StockTransfers" ("DestinationWarehouseId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_StockTransfers_SourceWarehouseId" ON inv."StockTransfers" ("SourceWarehouseId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE UNIQUE INDEX "IX_StockTransfers_TransferNumber" ON inv."StockTransfers" ("TransferNumber");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE UNIQUE INDEX "IX_SupplierProducts_ProductId" ON inv."SupplierProducts" ("ProductId") WHERE "IsPreferred" AND "IsActive";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE UNIQUE INDEX "IX_SupplierProducts_SupplierId_ProductId" ON inv."SupplierProducts" ("SupplierId", "ProductId") WHERE "IsActive";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE INDEX "IX_WarehouseKeepers_EmployeeId" ON inv."WarehouseKeepers" ("EmployeeId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE UNIQUE INDEX "IX_Warehouses_Code" ON inv."Warehouses" ("Code");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE OR REPLACE FUNCTION inv.stock_transactions_immutable() RETURNS trigger AS $$
    BEGIN
        RAISE EXCEPTION 'inv.StockTransactions is insert-only; UPDATE and DELETE are not permitted (FR-TRX-003).';
    END;
    $$ LANGUAGE plpgsql;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE TRIGGER trg_stock_transactions_immutable
    BEFORE UPDATE OR DELETE ON inv."StockTransactions"
    FOR EACH ROW EXECUTE FUNCTION inv.stock_transactions_immutable();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    REVOKE UPDATE, DELETE ON inv."StockTransactions" FROM PUBLIC;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE SEQUENCE inv.ben_number_seq AS bigint START WITH 1 INCREMENT BY 1;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE SEQUENCE inv.sku_number_seq AS bigint START WITH 1 INCREMENT BY 1;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE SEQUENCE inv.rcv_number_seq AS bigint START WITH 1 INCREMENT BY 1;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE SEQUENCE inv.dst_number_seq AS bigint START WITH 1 INCREMENT BY 1;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE SEQUENCE inv.ret_number_seq AS bigint START WITH 1 INCREMENT BY 1;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE SEQUENCE inv.trf_number_seq AS bigint START WITH 1 INCREMENT BY 1;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    CREATE SEQUENCE inv.adj_number_seq AS bigint START WITH 1 INCREMENT BY 1;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922100016_InitialInv') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260922100016_InitialInv', '10.0.11');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922105554_N5NeedCancellationReason') THEN
    ALTER TABLE inv."BeneficiaryNeeds" ADD "CancellationReason" character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922105554_N5NeedCancellationReason') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260922105554_N5NeedCancellationReason', '10.0.11');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922112106_N6ReceiptConfirmedBy') THEN
    ALTER TABLE inv."StockReceipts" ADD "ConfirmedByEmployeeId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922112106_N6ReceiptConfirmedBy') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260922112106_N6ReceiptConfirmedBy', '10.0.11');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922113659_N7DistributionProofFile') THEN
    CREATE TABLE inv."DistributionProofFiles" (
        "Id" uuid NOT NULL,
        "DistributionId" uuid NOT NULL,
        "OriginalName" character varying(260) NOT NULL,
        "RelativePath" character varying(500) NOT NULL,
        "ContentType" character varying(100) NOT NULL,
        "SizeBytes" bigint NOT NULL,
        "Sha256" character varying(64) NOT NULL,
        "UploadedByEmployeeId" uuid NOT NULL,
        "IsActive" boolean NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "UpdatedAtUtc" timestamp with time zone,
        CONSTRAINT "PK_DistributionProofFiles" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_DistributionProofFiles_Distributions_DistributionId" FOREIGN KEY ("DistributionId") REFERENCES inv."Distributions" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922113659_N7DistributionProofFile') THEN
    CREATE INDEX "IX_DistributionProofFiles_DistributionId" ON inv."DistributionProofFiles" ("DistributionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922113659_N7DistributionProofFile') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260922113659_N7DistributionProofFile', '10.0.11');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922114552_N8ReturnConfirmCancel') THEN
    ALTER TABLE inv."StockReturns" ADD "CancelReason" character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922114552_N8ReturnConfirmCancel') THEN
    ALTER TABLE inv."StockReturns" ADD "CancelledByEmployeeId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922114552_N8ReturnConfirmCancel') THEN
    ALTER TABLE inv."StockReturns" ADD "ConfirmedByEmployeeId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922114552_N8ReturnConfirmCancel') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260922114552_N8ReturnConfirmCancel', '10.0.11');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922120843_N9SettingsAndExpiryAlert') THEN
    ALTER TABLE inv."ProductBatches" ADD "ExpiryNotifiedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922120843_N9SettingsAndExpiryAlert') THEN
    CREATE TABLE inv."Settings" (
        "Key" character varying(100) NOT NULL,
        "Value" character varying(500) NOT NULL,
        "Category" character varying(50) NOT NULL,
        "Description" character varying(500),
        "ModifiedAt" timestamp with time zone,
        "ModifiedBy" uuid,
        CONSTRAINT "PK_Settings" PRIMARY KEY ("Key")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260922120843_N9SettingsAndExpiryAlert') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260922120843_N9SettingsAndExpiryAlert', '10.0.11');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260923221823_INVFIX1DistributionItemOverride') THEN
    ALTER TABLE inv."DistributionItems" ADD "IsBatchOverridden" boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260923221823_INVFIX1DistributionItemOverride') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260923221823_INVFIX1DistributionItemOverride', '10.0.11');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260923231116_INVFIX2ImplicitBatchKeyAndAdjustmentBatch') THEN
    DROP INDEX inv."IX_ProductBatches_ProductId_BatchNumber";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260923231116_INVFIX2ImplicitBatchKeyAndAdjustmentBatch') THEN
    ALTER TABLE inv."StockAdjustmentItems" ALTER COLUMN "BatchId" DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260923231116_INVFIX2ImplicitBatchKeyAndAdjustmentBatch') THEN
    CREATE UNIQUE INDEX "UX_ProductBatches_Implicit" ON inv."ProductBatches" ("ProductId", "SupplierId", "UnitValue") NULLS NOT DISTINCT WHERE "IsActive" AND "BatchNumber" = '(none)';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260923231116_INVFIX2ImplicitBatchKeyAndAdjustmentBatch') THEN
    CREATE UNIQUE INDEX "UX_ProductBatches_Tracked" ON inv."ProductBatches" ("ProductId", "BatchNumber") WHERE "IsActive" AND "BatchNumber" <> '(none)';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260923231116_INVFIX2ImplicitBatchKeyAndAdjustmentBatch') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260923231116_INVFIX2ImplicitBatchKeyAndAdjustmentBatch', '10.0.11');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924003545_INVFIX5SettingsAuditCollationTruncateGuard') THEN
    CREATE COLLATION IF NOT EXISTS public.ar_eg_icu (provider = icu, locale = 'ar-EG', deterministic = true);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924003545_INVFIX5SettingsAuditCollationTruncateGuard') THEN
    ALTER TABLE inv."Warehouses" ALTER COLUMN "NameAr" TYPE character varying(150) COLLATE ar_eg_icu;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924003545_INVFIX5SettingsAuditCollationTruncateGuard') THEN
    ALTER TABLE inv."UnitsOfMeasure" ALTER COLUMN "NameAr" TYPE character varying(150) COLLATE ar_eg_icu;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924003545_INVFIX5SettingsAuditCollationTruncateGuard') THEN
    ALTER TABLE inv."Suppliers" ALTER COLUMN "NameAr" TYPE character varying(150) COLLATE ar_eg_icu;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924003545_INVFIX5SettingsAuditCollationTruncateGuard') THEN
    ALTER TABLE inv."SocialStatuses" ALTER COLUMN "NameAr" TYPE character varying(150) COLLATE ar_eg_icu;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924003545_INVFIX5SettingsAuditCollationTruncateGuard') THEN
    ALTER TABLE inv."Products" ALTER COLUMN "NameAr" TYPE character varying(150) COLLATE ar_eg_icu;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924003545_INVFIX5SettingsAuditCollationTruncateGuard') THEN
    ALTER TABLE inv."ProductCategories" ALTER COLUMN "NameAr" TYPE character varying(150) COLLATE ar_eg_icu;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924003545_INVFIX5SettingsAuditCollationTruncateGuard') THEN
    ALTER TABLE inv."ContributionKinds" ALTER COLUMN "NameAr" TYPE character varying(150) COLLATE ar_eg_icu;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924003545_INVFIX5SettingsAuditCollationTruncateGuard') THEN
    ALTER TABLE inv."CaseTypes" ALTER COLUMN "NameAr" TYPE character varying(150) COLLATE ar_eg_icu;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924003545_INVFIX5SettingsAuditCollationTruncateGuard') THEN
    ALTER TABLE inv."Beneficiaries" ALTER COLUMN "FullNameAr" TYPE character varying(150) COLLATE ar_eg_icu;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924003545_INVFIX5SettingsAuditCollationTruncateGuard') THEN
    CREATE TRIGGER trg_stock_transactions_no_truncate
    BEFORE TRUNCATE ON inv."StockTransactions"
    FOR EACH STATEMENT EXECUTE FUNCTION inv.stock_transactions_immutable();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924003545_INVFIX5SettingsAuditCollationTruncateGuard') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260924003545_INVFIX5SettingsAuditCollationTruncateGuard', '10.0.11');
    END IF;
END $EF$;
COMMIT;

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

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924130611_SPLITBEN') THEN
    ALTER TABLE inv."DistributionItems" DROP CONSTRAINT "FK_DistributionItems_BeneficiaryNeeds_NeedId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924130611_SPLITBEN') THEN
    ALTER TABLE inv."Distributions" DROP CONSTRAINT "FK_Distributions_Beneficiaries_BeneficiaryId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924130611_SPLITBEN') THEN
    ALTER TABLE inv."StockReturns" DROP CONSTRAINT "FK_StockReturns_Beneficiaries_BeneficiaryId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260924130611_SPLITBEN') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260924130611_SPLITBEN', '10.0.11');
    END IF;
END $EF$;
COMMIT;

