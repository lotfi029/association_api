-- FC A2 (FamilyCaseDataV1) snapshot - READ-ONLY, no hard-coded numbers. Run before and after the migration: per table,
-- the row count and an md5 of every KEPT column (FamilyCaseDataV1 is additive: every existing column is kept, and
-- MonthlyIncome must not change). Equal output before and after = the kept data did not change.
--   psql -X -A -t -v ON_ERROR_STOP=1 -f tools/proofs/A2-snapshot.sql
\set QUIET on
SELECT 'family' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FamilyNumber", "NameAr", "Phone", "PriorityId",
  "DeclaredHouseholdSize", "Address", "Notes", "RegisteredOn", "IncomeStatusId", "MonthlyIncome", "IncomeSources",
  "MergedIntoId", "Status", "StatusSince", "StatusReason", "IsActive", "CreatedAtUtc"), E'\n' ORDER BY "Id"), '')) FROM ben."Families";
SELECT 'family.MonthlyIncome' AS t, count("MonthlyIncome"), md5(coalesce(string_agg(concat_ws('|', "Id", "MonthlyIncome"), E'\n' ORDER BY "Id"), '')) FROM ben."Families";
SELECT 'person' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FamilyId", "BeneficiaryNumber", "FullNameAr",
  "Nickname", "IdType", "Relation", "RelationOther", "IsHead", "Gender", "NationalId", "DateOfBirth", "Phone", "IsOrphan",
  "SocialStatusId", "EducationStatusId", "EducationDetail", "WorkStatusId", "Occupation", "HealthStatusId", "HasDisability",
  "HealthNotes", "Status", "StatusDate", "StatusReason", "IsWaiting", "WaitingSince", "WaitingReason", "Notes", "CreatedAtUtc"),
  E'\n' ORDER BY "Id"), '')) FROM ben."Beneficiaries";
SELECT 'casetype' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "FamilyId", "CaseTypeId"), E'\n'
  ORDER BY "FamilyId", "CaseTypeId"), '')) FROM ben."FamilyCaseTypes";
SELECT 'attachment' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FamilyId", "BeneficiaryId", "Title", "OriginalName",
  "ContentType", "SizeBytes", "StoragePath", "Sha256", "IsImage", "UploadedByEmployeeId", "UploadedAtUtc", "IsActive"),
  E'\n' ORDER BY "Id"), '')) FROM ben."Attachments";
SELECT 'events' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "FamilyId"), E'\n' ORDER BY "Id"), '')) FROM ben."FamilyEvents";
SELECT 'socialstatus' AS t, count(*), md5(coalesce(string_agg(concat_ws('|', "Id", "NameAr", "IsActive"), E'\n' ORDER BY "Id"), '')) FROM ben."SocialStatuses";
SELECT 'fin.Sponsorships' AS t, count(*) FROM fin."Sponsorships";
SELECT 'inv.Distributions' AS t, count(*) FROM inv."Distributions";
SELECT 'kit.MealDistributionLines' AS t, count(*) FROM kit."MealDistributionLines";
