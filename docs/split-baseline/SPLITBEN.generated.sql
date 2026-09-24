START TRANSACTION;
ALTER TABLE inv."DistributionItems" DROP CONSTRAINT "FK_DistributionItems_BeneficiaryNeeds_NeedId";

ALTER TABLE inv."Distributions" DROP CONSTRAINT "FK_Distributions_Beneficiaries_BeneficiaryId";

ALTER TABLE inv."StockReturns" DROP CONSTRAINT "FK_StockReturns_Beneficiaries_BeneficiaryId";

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20260924130611_SPLITBEN', '10.0.11');

COMMIT;

