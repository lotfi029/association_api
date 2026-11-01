-- FC A1 (FamilyRenameV1) snapshot - READ-ONLY, no hard-coded numbers (review F5b). Run with psql before and after the
-- migration: it detects which names exist and prints, per table, the row count and an md5 of every KEPT column (under the
-- names of that moment, in the same column order and the same text form), plus the cross-module row counts. Equal output
-- before and after = the kept data did not change. The values that MOVE (family social status -> head, IsActive ->
-- Status) are proved by A1-moves.sql, not here.
--   psql -X -A -t -v ON_ERROR_STOP=1 -f tools/proofs/A1-snapshot.sql
\set QUIET on
SELECT to_regclass('ben."Families"') IS NOT NULL AS post \gset
\if :post
SELECT 'family' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FamilyNumber", "NameAr", "Phone", "PriorityId",
  "DeclaredHouseholdSize", "Address", "Notes", "RegisteredOn", "IncomeStatusId", "MonthlyIncome", "IncomeSources",
  "MergedIntoId", "CreatedAtUtc"), E'\n' ORDER BY "Id"), '')) FROM ben."Families";
SELECT 'person' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FamilyId", "BeneficiaryNumber", "FullNameAr",
  "Relation", "RelationOther", "IsHead", "Gender", "NationalId", "DateOfBirth", "Phone", "IsOrphan", "EducationStatusId",
  "EducationDetail", "WorkStatusId", "Occupation", "HealthStatusId", "HasDisability", "HealthNotes", "Status",
  "StatusDate", "StatusReason", "Notes", "IsActive", "CreatedAtUtc"), E'\n' ORDER BY "Id"), '')) FROM ben."Beneficiaries";
SELECT 'casetype' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "FamilyId", "CaseTypeId"), E'\n'
  ORDER BY "FamilyId", "CaseTypeId"), '')) FROM ben."FamilyCaseTypes";
SELECT 'attachment' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FamilyId", "Title", "OriginalName",
  "ContentType", "SizeBytes", "StoragePath", "Sha256", "IsImage", "UploadedByEmployeeId", "UploadedAtUtc", "IsActive"),
  E'\n' ORDER BY "Id"), '')) FROM ben."Attachments";
SELECT 'fin.Sponsorships family/person' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FamilyId", "BeneficiaryId"), E'\n' ORDER BY "Id"), '')) FROM fin."Sponsorships";
SELECT 'fin.SponsorshipEvents' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FromFamilyId", "ToFamilyId", "BeneficiaryId"), E'\n' ORDER BY "Id"), '')) FROM fin."SponsorshipEvents";
SELECT 'fin.Borrowers' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FamilyId"), E'\n' ORDER BY "Id"), '')) FROM fin."Borrowers";
SELECT 'fin.FinancialTransactions payee' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "PayeeFamilyId"), E'\n' ORDER BY "Id"), '')) FROM fin."FinancialTransactions";
SELECT 'inv.Distributions' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FamilyId"), E'\n' ORDER BY "Id"), '')) FROM inv."Distributions";
SELECT 'inv.StockReturns' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FamilyId"), E'\n' ORDER BY "Id"), '')) FROM inv."StockReturns";
SELECT 'kit.MealDistributionLines' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FamilyId"), E'\n' ORDER BY "Id"), '')) FROM kit."MealDistributionLines";
\else
SELECT 'family' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "BeneficiaryNumber", "FullNameAr", "Phone", "PriorityId",
  "HouseholdSize", "Address", "Notes", "RegisteredOn", "IncomeStatusId", "MonthlyIncome", "IncomeSources",
  "MergedIntoId", "CreatedAtUtc"), E'\n' ORDER BY "Id"), '')) FROM ben."Beneficiaries";
SELECT 'person' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FamilyId", "MemberNumber", "FullNameAr",
  "Relation", "RelationOther", "IsHead", "Gender", "NationalId", "DateOfBirth", "Phone", "IsOrphan", "EducationStatusId",
  "EducationDetail", "WorkStatusId", "Occupation", "HealthStatusId", "HasDisability", "HealthNotes", "Status",
  "StatusDate", "StatusReason", "Notes", "IsActive", "CreatedAtUtc"), E'\n' ORDER BY "Id"), '')) FROM ben."FamilyMembers";
SELECT 'casetype' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "BeneficiaryId", "CaseTypeId"), E'\n'
  ORDER BY "BeneficiaryId", "CaseTypeId"), '')) FROM ben."BeneficiaryCaseTypes";
SELECT 'attachment' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "BeneficiaryId", "Title", "OriginalName",
  "ContentType", "SizeBytes", "StoragePath", "Sha256", "IsImage", "UploadedByEmployeeId", "UploadedAtUtc", "IsActive"),
  E'\n' ORDER BY "Id"), '')) FROM ben."BeneficiaryAttachments";
SELECT 'fin.Sponsorships family/person' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "BeneficiaryId", "MemberId"), E'\n' ORDER BY "Id"), '')) FROM fin."Sponsorships";
SELECT 'fin.SponsorshipEvents' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FromBeneficiaryId", "ToBeneficiaryId", "MemberId"), E'\n' ORDER BY "Id"), '')) FROM fin."SponsorshipEvents";
SELECT 'fin.Borrowers' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "BeneficiaryId"), E'\n' ORDER BY "Id"), '')) FROM fin."Borrowers";
SELECT 'fin.FinancialTransactions payee' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "PayeeBeneficiaryId"), E'\n' ORDER BY "Id"), '')) FROM fin."FinancialTransactions";
SELECT 'inv.Distributions' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "BeneficiaryId"), E'\n' ORDER BY "Id"), '')) FROM inv."Distributions";
SELECT 'inv.StockReturns' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "BeneficiaryId"), E'\n' ORDER BY "Id"), '')) FROM inv."StockReturns";
SELECT 'kit.MealDistributionLines' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "BeneficiaryId"), E'\n' ORDER BY "Id"), '')) FROM kit."MealDistributionLines";
\endif
