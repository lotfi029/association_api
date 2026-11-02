-- FC A1 procedure step b (dev only, like BS's bs_snap): copies every KEPT column of the four ben tables and the renamed
-- cross-module columns, under the PRE-A1 names, into schema fc_snap, so A1-compare.sql can run EXCEPT both ways after the
-- migration. Never run on production (the production proof is A1-snapshot.sql's count + md5 before and after).
--   psql -X -v ON_ERROR_STOP=1 -f tools/proofs/A1-capture.sql
DROP SCHEMA IF EXISTS fc_snap CASCADE;
CREATE SCHEMA fc_snap;
CREATE TABLE fc_snap.family AS SELECT "Id", "BeneficiaryNumber" AS number, "FullNameAr" AS name, "Phone", "PriorityId",
  "HouseholdSize" AS size, "Address", "Notes", "RegisteredOn", "IncomeStatusId", "MonthlyIncome", "IncomeSources",
  "MergedIntoId", "CreatedAtUtc", "IsActive", "SocialStatusId" FROM ben."Beneficiaries";
CREATE TABLE fc_snap.person AS SELECT "Id", "FamilyId", "MemberNumber" AS number, "FullNameAr", "Relation", "RelationOther",
  "IsHead", "Gender", "NationalId", "DateOfBirth", "Phone", "IsOrphan", "EducationStatusId", "EducationDetail",
  "WorkStatusId", "Occupation", "HealthStatusId", "HasDisability", "HealthNotes", "Status", "StatusDate", "StatusReason",
  "Notes", "IsActive", "CreatedAtUtc" FROM ben."FamilyMembers";
CREATE TABLE fc_snap.casetype AS SELECT "BeneficiaryId" AS family_id, "CaseTypeId" FROM ben."BeneficiaryCaseTypes";
CREATE TABLE fc_snap.attachment AS SELECT "Id", "BeneficiaryId" AS family_id, "Title", "OriginalName", "ContentType",
  "SizeBytes", "StoragePath", "Sha256", "IsImage", "UploadedByEmployeeId", "UploadedAtUtc", "IsActive" FROM ben."BeneficiaryAttachments";
CREATE TABLE fc_snap.sponsorship AS SELECT "Id", "BeneficiaryId" AS family_id, "MemberId" AS person_id FROM fin."Sponsorships";
CREATE TABLE fc_snap.sponsorship_event AS SELECT "Id", "FromBeneficiaryId" AS from_family, "ToBeneficiaryId" AS to_family, "MemberId" AS person_id FROM fin."SponsorshipEvents";
CREATE TABLE fc_snap.borrower AS SELECT "Id", "BeneficiaryId" AS family_id FROM fin."Borrowers";
CREATE TABLE fc_snap.payee AS SELECT "Id", "PayeeBeneficiaryId" AS family_id FROM fin."FinancialTransactions";
CREATE TABLE fc_snap.distribution AS SELECT "Id", "BeneficiaryId" AS family_id FROM inv."Distributions";
CREATE TABLE fc_snap.stock_return AS SELECT "Id", "BeneficiaryId" AS family_id FROM inv."StockReturns";
CREATE TABLE fc_snap.meal_line AS SELECT "Id", "BeneficiaryId" AS family_id FROM kit."MealDistributionLines";
SELECT 'captured' AS step, (SELECT count(*) FROM fc_snap.family) AS families, (SELECT count(*) FROM fc_snap.person) AS persons;
