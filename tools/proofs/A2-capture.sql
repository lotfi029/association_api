-- FC A2: a full copy of the kept columns before FamilyCaseDataV1, in schema fc_snap_a2 (dev only; dropped after the
-- proof). A2-compare.sql then runs EXCEPT both ways.
DROP SCHEMA IF EXISTS fc_snap_a2 CASCADE;
CREATE SCHEMA fc_snap_a2;
CREATE TABLE fc_snap_a2.families AS SELECT "Id", "FamilyNumber", "NameAr", "Phone", "PriorityId", "DeclaredHouseholdSize",
  "Address", "Notes", "RegisteredOn", "IncomeStatusId", "MonthlyIncome", "IncomeSources", "MergedIntoId", "Status", "StatusSince",
  "StatusReason", "IsActive", "CreatedAtUtc" FROM ben."Families";
CREATE TABLE fc_snap_a2.people AS SELECT "Id", "FamilyId", "BeneficiaryNumber", "FullNameAr", "Nickname", "IdType", "Relation",
  "RelationOther", "IsHead", "Gender", "NationalId", "DateOfBirth", "Phone", "IsOrphan", "SocialStatusId", "EducationStatusId",
  "EducationDetail", "WorkStatusId", "Occupation", "HealthStatusId", "HasDisability", "HealthNotes", "Status", "StatusDate",
  "StatusReason", "IsWaiting", "WaitingSince", "WaitingReason", "Notes", "CreatedAtUtc" FROM ben."Beneficiaries";
CREATE TABLE fc_snap_a2.casetypes AS SELECT "FamilyId", "CaseTypeId" FROM ben."FamilyCaseTypes";
CREATE TABLE fc_snap_a2.attachments AS SELECT "Id", "FamilyId", "BeneficiaryId", "Title", "OriginalName", "ContentType",
  "SizeBytes", "StoragePath", "Sha256", "IsImage", "UploadedByEmployeeId", "UploadedAtUtc", "IsActive" FROM ben."Attachments";
