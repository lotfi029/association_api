-- NWF N1 (Q7): run BEFORE the NwfN1Needs migration. Returns one row per clash; 0 rows = the migration is safe.
--   A clash is two or more income lines of one family for the same person (or the family itself) and the same income
--   type. They differed only by their old need line; the migration rebuilds UX_FamilyIncomes_Line on
--   (FamilyId, BeneficiaryId, IncomeTypeId) NULLS NOT DISTINCT and stops with an exception while any group remains.
--   Merge the listed lines by hand in the app, then run this again until it returns 0 rows.
-- Read-only, and it reads only pre-NWF tables (it also returns 0 rows after the migration):
--   docker compose exec -T db psql -U postgres -d ams_modular -At -v ON_ERROR_STOP=1 < ben_nwf_income_clash_check.sql
SELECT f."FamilyNumber" AS family_number,
       COALESCE(b."BeneficiaryNumber", 'الأسرة') AS person,
       t."NameAr" AS income_type,
       count(*) AS lines,
       string_agg(i."Id"::text, ', ' ORDER BY i."Id") AS line_ids
FROM ben."FamilyIncomes" i
JOIN ben."Families" f ON f."Id" = i."FamilyId"
LEFT JOIN ben."Beneficiaries" b ON b."Id" = i."BeneficiaryId"
JOIN ben."IncomeTypes" t ON t."Id" = i."IncomeTypeId"
GROUP BY i."FamilyId", i."BeneficiaryId", i."IncomeTypeId", f."FamilyNumber", b."BeneficiaryNumber", t."NameAr"
HAVING count(*) > 1
ORDER BY f."FamilyNumber", person, t."NameAr";
