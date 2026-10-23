-- FAM-A0 (FAMILIES-PLAN §5, FAM-A0-PLAN-REVIEW R2/R7, review-2 M2/M6): the duplicate national-ID pre-check over
-- ben."Beneficiaries", every status. READ-ONLY - it changes nothing and may run on production.
--
-- Run (see PROGRESS ## FAM-A0 for the exact local and production commands):
--   psql ... -v ON_ERROR_STOP=1 -f - < scripts/fam/a0-duplicate-nid.sql
--
-- The normalisation rule (recorded for A1 as EgyptianNationalId.Normalize, one rule for SQL and C#):
--   btrim -> Arabic-Indic (U+0660..0669) and Persian (U+06F0..06F9) digits to 0-9 -> strip every non-digit -> '' = null.
--
-- "parses" mirrors SharedKernel EgyptianNationalId.TryParse EXACTLY (M6), applied to the value it would be given:
--   exactly 14 chars, all ASCII 0-9 (no trim - TryParse does not trim), century digit 2 (1900) or 3 (2000), month 1..12,
--   day 1..days-in-month, date of birth <= today (Africa/Cairo), governorate code (digits 8-9) in
--   {01-04, 11-19, 21-29, 31-35, 88}. The 14th (check) digit is never enforced - TryParse doesn't.

SET default_transaction_read_only = on;
BEGIN;

-- M2 self-check: the translate() lists are 20 characters to 20. Must print t.
SELECT 'self-check translate' AS check,
       translate('٢٩۰١', '٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹', '01234567890123456789') = '2901' AS ok,
       length('٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹') AS from_len, length('01234567890123456789') AS to_len;

-- The normalised value (fam_a0_nid) and TryParse's rules (fam_a0_parse) are CTEs repeated per query: a read-only
-- transaction refuses even TEMP views.

-- Q1: duplicates as stored (every status).
WITH fam_a0_nid AS (
SELECT b."Id", b."BeneficiaryNumber", b."FullNameAr", b."IsActive", b."RegisteredOn", b."NationalId" AS raw,
       nullif(regexp_replace(translate(btrim(b."NationalId"), '٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹', '01234567890123456789'),
                             '[^0-9]', '', 'g'), '') AS nid
FROM ben."Beneficiaries" b)
SELECT 'Q1 as stored' AS query, raw AS national_id, count(*) AS n,
       string_agg("BeneficiaryNumber" || ' ' || "FullNameAr"
                  || CASE WHEN "IsActive" THEN ' (نشط)' ELSE ' (غير نشط)' END || ' ' || "RegisteredOn",
                  ' | ' ORDER BY "RegisteredOn", "BeneficiaryNumber") AS rows
FROM fam_a0_nid WHERE raw IS NOT NULL
GROUP BY raw HAVING count(*) > 1 ORDER BY raw;

-- Q2: duplicates after normalisation (every status). This is the set the new all-status unique index would refuse.
WITH fam_a0_nid AS (
SELECT b."Id", b."BeneficiaryNumber", b."FullNameAr", b."IsActive", b."RegisteredOn", b."NationalId" AS raw,
       nullif(regexp_replace(translate(btrim(b."NationalId"), '٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹', '01234567890123456789'),
                             '[^0-9]', '', 'g'), '') AS nid
FROM ben."Beneficiaries" b)
SELECT 'Q2 normalised' AS query, nid AS national_id, count(*) AS n,
       string_agg("BeneficiaryNumber" || ' ' || "FullNameAr"
                  || CASE WHEN "IsActive" THEN ' (نشط)' ELSE ' (غير نشط)' END || ' ' || "RegisteredOn"
                  || ' [' || raw || ']',
                  ' | ' ORDER BY "RegisteredOn", "BeneficiaryNumber") AS rows
FROM fam_a0_nid WHERE nid IS NOT NULL
GROUP BY nid HAVING count(*) > 1 ORDER BY nid;

-- The counts.
WITH fam_a0_nid AS (
SELECT b."Id", b."BeneficiaryNumber", b."FullNameAr", b."IsActive", b."RegisteredOn", b."NationalId" AS raw,
       nullif(regexp_replace(translate(btrim(b."NationalId"), '٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹', '01234567890123456789'),
                             '[^0-9]', '', 'g'), '') AS nid
FROM ben."Beneficiaries" b),
fam_a0_parse AS (
SELECT v.*,
       -- Nested CASE, not AND: Postgres does not promise AND's evaluation order, and the casts must only see 14 digits.
       CASE WHEN v.val !~ '^[0-9]{14}$' THEN false
            WHEN substr(v.val, 1, 1) NOT IN ('2', '3') THEN false
            WHEN substr(v.val, 4, 2)::int NOT BETWEEN 1 AND 12 THEN false
            WHEN substr(v.val, 6, 2)::int < 1
                 OR substr(v.val, 6, 2)::int > extract(day from (make_date(
                        (CASE substr(v.val, 1, 1) WHEN '2' THEN 1900 ELSE 2000 END) + substr(v.val, 2, 2)::int,
                        substr(v.val, 4, 2)::int, 1) + interval '1 month - 1 day'))::int THEN false
            WHEN make_date((CASE substr(v.val, 1, 1) WHEN '2' THEN 1900 ELSE 2000 END) + substr(v.val, 2, 2)::int,
                           substr(v.val, 4, 2)::int, substr(v.val, 6, 2)::int) > (now() AT TIME ZONE 'Africa/Cairo')::date THEN false
            WHEN substr(v.val, 8, 2)::int NOT IN (1,2,3,4,11,12,13,14,15,16,17,18,19,21,22,23,24,25,26,27,28,29,31,32,33,34,35,88) THEN false
            ELSE true END AS parses
FROM (SELECT n."Id", 'raw'::text AS form, n.raw AS val FROM fam_a0_nid n WHERE n.raw IS NOT NULL
      UNION ALL
      SELECT n."Id", 'normalised', n.nid FROM fam_a0_nid n WHERE n.nid IS NOT NULL) v)
SELECT 'total beneficiaries'                       AS metric, count(*) AS n FROM fam_a0_nid
UNION ALL SELECT 'active',                                    count(*) FROM fam_a0_nid WHERE "IsActive"
UNION ALL SELECT 'with a national id (not null)',             count(*) FROM fam_a0_nid WHERE raw IS NOT NULL
UNION ALL SELECT 'blank after btrim (stored non-null)',       count(*) FROM fam_a0_nid WHERE raw IS NOT NULL AND btrim(raw) = ''
UNION ALL SELECT 'parses as stored (TryParse rules)',         count(*) FROM fam_a0_parse WHERE form = 'raw' AND parses
UNION ALL SELECT 'malformed as stored',                       count(*) FROM fam_a0_parse WHERE form = 'raw' AND NOT parses
UNION ALL SELECT 'parses after normalisation',                count(*) FROM fam_a0_parse WHERE form = 'normalised' AND parses
UNION ALL SELECT 'malformed after normalisation',             count(*) FROM fam_a0_parse WHERE form = 'normalised' AND NOT parses
UNION ALL SELECT 'changed by normalisation',                  count(*) FROM fam_a0_nid WHERE raw IS DISTINCT FROM nid
UNION ALL SELECT 'non-digits left after btrim',               count(*) FROM fam_a0_nid WHERE raw IS NOT NULL AND btrim(raw) ~ '[^0-9]'
UNION ALL SELECT 'normalised to null (stored non-null)',      count(*) FROM fam_a0_nid WHERE raw IS NOT NULL AND nid IS NULL
UNION ALL SELECT 'duplicate groups as stored',                count(*) FROM (SELECT raw FROM fam_a0_nid WHERE raw IS NOT NULL GROUP BY raw HAVING count(*) > 1) d
UNION ALL SELECT 'duplicate groups normalised',               count(*) FROM (SELECT nid FROM fam_a0_nid WHERE nid IS NOT NULL GROUP BY nid HAVING count(*) > 1) d
UNION ALL SELECT 'rows in normalised duplicate groups',       coalesce(sum(c), 0) FROM (SELECT count(*) AS c FROM fam_a0_nid WHERE nid IS NOT NULL GROUP BY nid HAVING count(*) > 1) d;

ROLLBACK;
