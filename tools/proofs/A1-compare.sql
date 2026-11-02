-- FC A1 procedure step c: EXCEPT both ways between fc_snap (pre-A1) and the renamed tables (post-A1) over every kept
-- column - every line must be 0 - plus the two values the migration MOVES (A1-moves), proved explicitly.
--   psql -X -A -t -v ON_ERROR_STOP=1 -f tools/proofs/A1-compare.sql
\set QUIET on
SELECT 'family EXCEPT both ways', (SELECT count(*) FROM (
  (SELECT "Id", number, name, "Phone", "PriorityId", size, "Address", "Notes", "RegisteredOn", "IncomeStatusId", "MonthlyIncome", "IncomeSources", "MergedIntoId", "CreatedAtUtc" FROM fc_snap.family
   EXCEPT SELECT "Id", "FamilyNumber", "NameAr", "Phone", "PriorityId", "DeclaredHouseholdSize", "Address", "Notes", "RegisteredOn", "IncomeStatusId", "MonthlyIncome", "IncomeSources", "MergedIntoId", "CreatedAtUtc" FROM ben."Families")
  UNION ALL
  (SELECT "Id", "FamilyNumber", "NameAr", "Phone", "PriorityId", "DeclaredHouseholdSize", "Address", "Notes", "RegisteredOn", "IncomeStatusId", "MonthlyIncome", "IncomeSources", "MergedIntoId", "CreatedAtUtc" FROM ben."Families"
   EXCEPT SELECT "Id", number, name, "Phone", "PriorityId", size, "Address", "Notes", "RegisteredOn", "IncomeStatusId", "MonthlyIncome", "IncomeSources", "MergedIntoId", "CreatedAtUtc" FROM fc_snap.family)) d);
SELECT 'person EXCEPT both ways', (SELECT count(*) FROM (
  (SELECT * FROM fc_snap.person EXCEPT SELECT "Id", "FamilyId", "BeneficiaryNumber", "FullNameAr", "Relation", "RelationOther", "IsHead", "Gender", "NationalId", "DateOfBirth", "Phone", "IsOrphan", "EducationStatusId", "EducationDetail", "WorkStatusId", "Occupation", "HealthStatusId", "HasDisability", "HealthNotes", "Status", "StatusDate", "StatusReason", "Notes", "IsActive", "CreatedAtUtc" FROM ben."Beneficiaries")
  UNION ALL
  (SELECT "Id", "FamilyId", "BeneficiaryNumber", "FullNameAr", "Relation", "RelationOther", "IsHead", "Gender", "NationalId", "DateOfBirth", "Phone", "IsOrphan", "EducationStatusId", "EducationDetail", "WorkStatusId", "Occupation", "HealthStatusId", "HasDisability", "HealthNotes", "Status", "StatusDate", "StatusReason", "Notes", "IsActive", "CreatedAtUtc" FROM ben."Beneficiaries" EXCEPT SELECT * FROM fc_snap.person)) d);
SELECT 'casetype EXCEPT both ways', (SELECT count(*) FROM ((SELECT * FROM fc_snap.casetype EXCEPT SELECT "FamilyId", "CaseTypeId" FROM ben."FamilyCaseTypes") UNION ALL (SELECT "FamilyId", "CaseTypeId" FROM ben."FamilyCaseTypes" EXCEPT SELECT * FROM fc_snap.casetype)) d);
SELECT 'attachment EXCEPT both ways', (SELECT count(*) FROM (
  (SELECT * FROM fc_snap.attachment EXCEPT SELECT "Id", "FamilyId", "Title", "OriginalName", "ContentType", "SizeBytes", "StoragePath", "Sha256", "IsImage", "UploadedByEmployeeId", "UploadedAtUtc", "IsActive" FROM ben."Attachments")
  UNION ALL
  (SELECT "Id", "FamilyId", "Title", "OriginalName", "ContentType", "SizeBytes", "StoragePath", "Sha256", "IsImage", "UploadedByEmployeeId", "UploadedAtUtc", "IsActive" FROM ben."Attachments" EXCEPT SELECT * FROM fc_snap.attachment)) d);
SELECT 'attachments with a person (new column, must be 0)', count(*) FROM ben."Attachments" WHERE "BeneficiaryId" IS NOT NULL;
SELECT 'fin.Sponsorships EXCEPT both ways', (SELECT count(*) FROM ((SELECT * FROM fc_snap.sponsorship EXCEPT SELECT "Id", "FamilyId", "BeneficiaryId" FROM fin."Sponsorships") UNION ALL (SELECT "Id", "FamilyId", "BeneficiaryId" FROM fin."Sponsorships" EXCEPT SELECT * FROM fc_snap.sponsorship)) d);
SELECT 'fin.SponsorshipEvents EXCEPT both ways', (SELECT count(*) FROM ((SELECT * FROM fc_snap.sponsorship_event EXCEPT SELECT "Id", "FromFamilyId", "ToFamilyId", "BeneficiaryId" FROM fin."SponsorshipEvents") UNION ALL (SELECT "Id", "FromFamilyId", "ToFamilyId", "BeneficiaryId" FROM fin."SponsorshipEvents" EXCEPT SELECT * FROM fc_snap.sponsorship_event)) d);
SELECT 'fin.Borrowers EXCEPT both ways', (SELECT count(*) FROM ((SELECT * FROM fc_snap.borrower EXCEPT SELECT "Id", "FamilyId" FROM fin."Borrowers") UNION ALL (SELECT "Id", "FamilyId" FROM fin."Borrowers" EXCEPT SELECT * FROM fc_snap.borrower)) d);
SELECT 'fin.FinancialTransactions payee EXCEPT both ways', (SELECT count(*) FROM ((SELECT * FROM fc_snap.payee EXCEPT SELECT "Id", "PayeeFamilyId" FROM fin."FinancialTransactions") UNION ALL (SELECT "Id", "PayeeFamilyId" FROM fin."FinancialTransactions" EXCEPT SELECT * FROM fc_snap.payee)) d);
SELECT 'inv.Distributions EXCEPT both ways', (SELECT count(*) FROM ((SELECT * FROM fc_snap.distribution EXCEPT SELECT "Id", "FamilyId" FROM inv."Distributions") UNION ALL (SELECT "Id", "FamilyId" FROM inv."Distributions" EXCEPT SELECT * FROM fc_snap.distribution)) d);
SELECT 'inv.StockReturns EXCEPT both ways', (SELECT count(*) FROM ((SELECT * FROM fc_snap.stock_return EXCEPT SELECT "Id", "FamilyId" FROM inv."StockReturns") UNION ALL (SELECT "Id", "FamilyId" FROM inv."StockReturns" EXCEPT SELECT * FROM fc_snap.stock_return)) d);
SELECT 'kit.MealDistributionLines EXCEPT both ways', (SELECT count(*) FROM ((SELECT * FROM fc_snap.meal_line EXCEPT SELECT "Id", "FamilyId" FROM kit."MealDistributionLines") UNION ALL (SELECT "Id", "FamilyId" FROM kit."MealDistributionLines" EXCEPT SELECT * FROM fc_snap.meal_line)) d);
-- the MOVES
SELECT 'IsActive=false <> Status=4 (must be 0)', count(*) FROM fc_snap.family s JOIN ben."Families" f USING ("Id") WHERE (NOT s."IsActive") <> (f."Status" = 4);
SELECT 'generated IsActive <> old IsActive (must be 0)', count(*) FROM fc_snap.family s JOIN ben."Families" f USING ("Id") WHERE s."IsActive" <> f."IsActive";
SELECT 'social status backup = old family column, EXCEPT both ways (must be 0)', (SELECT count(*) FROM ((SELECT "Id", "SocialStatusId" FROM fc_snap.family EXCEPT SELECT "FamilyId", "SocialStatusId" FROM ben."FamilySocialStatusBackup") UNION ALL (SELECT "FamilyId", "SocialStatusId" FROM ben."FamilySocialStatusBackup" EXCEPT SELECT "Id", "SocialStatusId" FROM fc_snap.family)) d);
SELECT 'social status: ' || "Outcome", count(*) FROM ben."FamilySocialStatusBackup" GROUP BY "Outcome" ORDER BY 1;
SELECT 'copied rows whose head value differs from the family value (must be 0)', count(*) FROM ben."FamilySocialStatusBackup" b JOIN ben."Beneficiaries" p ON p."Id" = b."CopiedToBeneficiaryId" WHERE b."Outcome" = 'copied' AND p."SocialStatusId" <> b."SocialStatusId";
SELECT 'persons holding a social status that is not a copy (must be 0 right after A1)', count(*) FROM ben."Beneficiaries" p WHERE p."SocialStatusId" IS NOT NULL AND NOT EXISTS (SELECT 1 FROM ben."FamilySocialStatusBackup" b WHERE b."CopiedToBeneficiaryId" = p."Id");
SELECT 'persons with IdType <> 1 (must be 0 right after A1)', count(*) FROM ben."Beneficiaries" WHERE "IdType" <> 1;
