-- FC A0 (P2): proposes centres and villages from the OLD free-text family addresses. Read-only. Output = CSV rows
-- (governorate, centre, village, count) - PLACE NAMES ONLY, never a person's data. Run on production by the owner, review,
-- then a small follow-up migration seeds the approved list (A2 seeds the 27 governorates only).
--   psql -X -A -F, -t -f tools/proofs/address-seed-proposal.sql > ADDRESS-SEED-PROPOSAL.csv
-- Heuristic: a governorate name anywhere in the text; «مركز X» / «م. X» as the centre; «قرية X» / «عزبة X» / «نجع X» as
-- the village (X = the next word). Works on the pre-A1 (ben."Beneficiaries") and post-A1 (ben."Families") names.
\set QUIET on
SELECT to_regclass('ben."Families"') IS NOT NULL AS post \gset
\if :post
\set src 'ben."Families"'
\else
\set src 'ben."Beneficiaries"'
\endif
WITH gov(name) AS (VALUES ('القاهرة'),('الإسكندرية'),('بورسعيد'),('السويس'),('دمياط'),('الدقهلية'),('الشرقية'),('القليوبية'),
  ('كفر الشيخ'),('الغربية'),('المنوفية'),('البحيرة'),('الإسماعيلية'),('الجيزة'),('بني سويف'),('الفيوم'),('المنيا'),('أسيوط'),
  ('سوهاج'),('قنا'),('أسوان'),('الأقصر'),('البحر الأحمر'),('الوادي الجديد'),('مطروح'),('شمال سيناء'),('جنوب سيناء')),
a AS (SELECT "Address" AS t FROM :src WHERE "Address" IS NOT NULL AND btrim("Address") <> '')
SELECT coalesce((SELECT g.name FROM gov g WHERE a.t LIKE '%' || g.name || '%' LIMIT 1), '') AS governorate,
       coalesce(substring(a.t FROM '(?:مركز|م\.)\s*([^\s،,-]+)'), '') AS centre,
       coalesce(substring(a.t FROM '(?:قرية|عزبة|نجع)\s*([^\s،,-]+)'), '') AS village,
       count(*)
FROM a GROUP BY 1, 2, 3 ORDER BY 4 DESC, 1, 2, 3;
