-- FC review F5c: run on PRODUCTION (read-only) BEFORE RELEASE 1 (FamilyRenameV1). Every line is a count; none is a
-- blocker by itself - the runbook says what each means. Works on the pre-A1 names (ben."Beneficiaries" = family,
-- ben."FamilyMembers" = person) and stops with a clear message if A1 already ran.
--   psql -X -A -t -v ON_ERROR_STOP=1 -f tools/proofs/pre-release-1-checks.sql
\set QUIET on
SELECT to_regclass('ben."Families"') IS NOT NULL AS post \gset
\if :post
\echo 'FamilyRenameV1 already applied - these checks are for BEFORE release 1.'
\quit
\endif
-- 1) active heads per family: the copy of the family's social status (F6) needs exactly one; 0 = kept in the backup only
SELECT 'heads per family = ' || heads AS check, count(*) FROM (
  SELECT b."Id", count(m."Id") FILTER (WHERE m."IsHead" AND m."Status" = 1) AS heads
  FROM ben."Beneficiaries" b LEFT JOIN ben."FamilyMembers" m ON m."FamilyId" = b."Id" GROUP BY b."Id") x
GROUP BY heads ORDER BY heads;
-- 2) families with no active head but an active «رب الأسرة» member (F6 fallback: the earliest one gets the status)
SELECT 'no IsHead, has active Relation=Head' AS check, count(*) FROM ben."Beneficiaries" b
WHERE NOT EXISTS (SELECT 1 FROM ben."FamilyMembers" m WHERE m."FamilyId" = b."Id" AND m."IsHead" AND m."Status" = 1)
  AND EXISTS (SELECT 1 FROM ben."FamilyMembers" m WHERE m."FamilyId" = b."Id" AND m."Relation" = 1 AND m."Status" = 1);
-- 3) national-id duplicates under the new key (IdType 1, NationalId) - must be 0 before UX_Beneficiaries_IdNumber (F7)
SELECT 'duplicate (IdType=1, NationalId) groups' AS check, count(*) FROM (
  SELECT "NationalId" FROM ben."FamilyMembers" WHERE "NationalId" IS NOT NULL GROUP BY "NationalId" HAVING count(*) > 1) d;
-- 4) the family state that becomes Status
SELECT 'families IsActive=' || "IsActive" AS check, count(*) FROM ben."Beneficiaries" GROUP BY "IsActive" ORDER BY 1;
-- 5) persons that would already hold a social status (the column doesn't exist pre-A1 - always 0 here; re-checked post)
SELECT 'persons already holding SocialStatusId' AS check,
  CASE WHEN EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'ben' AND table_name = 'FamilyMembers'
    AND column_name = 'SocialStatusId') THEN -1 ELSE 0 END;
-- 6) identity quality (A1 rule 3 makes these "must complete on next edit", never a refusal on read)
SELECT 'persons without national id' AS check, count(*) FROM ben."FamilyMembers" WHERE "NationalId" IS NULL;
SELECT 'persons with a national id that is not 14 digits' AS check, count(*) FROM ben."FamilyMembers" WHERE "NationalId" !~ '^[0-9]{14}$';
-- 7) the rows the rename touches in the other modules (quote them; they must be equal after the deploy)
SELECT 'fin.Sponsorships' AS check, count(*) FROM fin."Sponsorships";
SELECT 'fin.Sponsorships with MemberId' AS check, count(*) FROM fin."Sponsorships" WHERE "MemberId" IS NOT NULL;
SELECT 'fin.Borrowers with BeneficiaryId' AS check, count(*) FROM fin."Borrowers" WHERE "BeneficiaryId" IS NOT NULL;
SELECT 'fin.FinancialTransactions payee' AS check, count(*) FROM fin."FinancialTransactions" WHERE "PayeeBeneficiaryId" IS NOT NULL;
SELECT 'inv.Distributions' AS check, count(*) FROM inv."Distributions";
SELECT 'inv.StockReturns with BeneficiaryId' AS check, count(*) FROM inv."StockReturns" WHERE "BeneficiaryId" IS NOT NULL;
SELECT 'kit.MealDistributionLines with BeneficiaryId' AS check, count(*) FROM kit."MealDistributionLines" WHERE "BeneficiaryId" IS NOT NULL;
