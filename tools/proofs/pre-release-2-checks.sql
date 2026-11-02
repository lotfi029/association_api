-- FC-FIX-1: run on PRODUCTION (read-only) BEFORE RELEASE 2 (FamilyCaseDataV1), after RELEASE 1 is in. Every line is a count.
--   psql -X -A -t -v ON_ERROR_STOP=1 -f tools/proofs/pre-release-2-checks.sql
\set QUIET on
SELECT to_regclass('ben."Families"') IS NOT NULL AS post_r1, to_regclass('ben."NeedLines"') IS NOT NULL AS post_r2 \gset
\if :post_r2
\echo 'FamilyCaseDataV1 already applied - these checks are for BEFORE release 2.'
\quit
\endif
\if :post_r1
\else
\echo 'RELEASE 1 (FamilyRenameV1) is not applied yet - run pre-release-1-checks.sql and release 1 first.'
\quit
\endif
-- 1) declared household sizes outside 1..50: FamilyCaseDataV1 adds CK_Families_HouseholdSize and STOPS on any (M1).
--    Must be 0 - correct each family with PUT /api/families/{id} (a size in 1..50, or empty) before release 2.
SELECT 'families with DeclaredHouseholdSize outside 1..50' AS check, count(*) FROM ben."Families"
WHERE "DeclaredHouseholdSize" IS NOT NULL AND "DeclaredHouseholdSize" NOT BETWEEN 1 AND 50;
