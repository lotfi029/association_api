-- FC-FIX-1 (H2): rows whose person/family waiting reason is the note of a medical (sensitive-root) need line - counts only.
WITH RECURSIVE tree AS (
  SELECT "Id", "Id" AS root FROM ben."NeedCategories" WHERE "ParentId" IS NULL AND "IsSensitive"
  UNION ALL SELECT c."Id", t.root FROM ben."NeedCategories" c JOIN tree t ON c."ParentId" = t."Id"),
med AS (SELECT l."StatusNote", n."FamilyId", n."BeneficiaryId" FROM ben."NeedLines" l JOIN ben."Needs" n ON n."Id" = l."NeedId"
        WHERE n."CategoryId" IN (SELECT "Id" FROM tree) AND l."StatusNote" IS NOT NULL)
SELECT 'persons' AS kind, count(DISTINCT b."Id") FROM ben."Beneficiaries" b JOIN med m ON m."BeneficiaryId" = b."Id" AND b."WaitingReason" = m."StatusNote"
UNION ALL
SELECT 'families', count(DISTINCT f."Id") FROM ben."Families" f JOIN med m ON m."FamilyId" = f."Id" AND f."StatusReason" = m."StatusNote";
