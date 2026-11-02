# Families and beneficiaries — database schema (v5, DDL)

> **v5 (2026-11-01):** the DDL for **`FAMILY-FINAL-ERD.md` v4** — needs are a category tree + needs + need lines + need documents (no `NeedTypes`, `NeedFields`, `MedicalNeeds`, `MedicalSpecialties`). Earlier: v4 was for ERD v3.1 (the ERD, the requirement check and the "what and why" of every table are there). This file replaces schema v3. PostgreSQL 15+, schema `ben`. EF Core generates the real migrations (`FamilyRenameV1`, then `FamilyCaseDataV1`); this is the reference for their end state, grouped by subject (not in creation order). Audit columns (`CreatedAtUtc`, `CreatedBy`, `UpdatedAtUtc`, `UpdatedBy`) and `xmin` are on every table and omitted below. Enums are `smallint` here; FC-A0 confirms the FAM storage convention.

---

## 1. Families and beneficiaries

```sql
-- renamed from ben."Beneficiaries" (FAM family table); existing columns kept unless noted
-- "BeneficiaryNumber" → "FamilyNumber"; "SocialStatusId" moved to the head then dropped; "IsActive" → "Status"
CREATE TABLE ben."Families" (
  "Id" uuid PRIMARY KEY,
  "FamilyNumber" varchar(20) NOT NULL UNIQUE,                    -- BEN_000123, values kept
  "NameAr" varchar(150) COLLATE ar_eg_icu NOT NULL,
  "Phone" varchar(30) NULL,
  "GovernorateId" uuid NULL REFERENCES ben."Governorates",
  "CenterId" uuid NULL REFERENCES ben."Centers",
  "VillageId" uuid NULL REFERENCES ben."Villages",
  "Address" varchar(300) NULL,                                    -- العنوان التفصيلي
  "PriorityId" uuid NULL REFERENCES ben."Priorities",
  "IncomeStatusId" uuid NULL REFERENCES ben."IncomeStatuses",
  "DeclaredHouseholdSize" int NULL CHECK ("DeclaredHouseholdSize" BETWEEN 1 AND 50),
  "BenefitsFromFoodBank" boolean NULL,
  "HasRationCard" boolean NULL,
  "Status" smallint NOT NULL DEFAULT 1 CHECK ("Status" BETWEEN 1 AND 4),   -- 1 Active 2 Waiting 3 Suspended 4 Inactive
  "StatusSince" date NULL,
  "StatusReason" varchar(300) NULL,
  "MergedIntoId" uuid NULL REFERENCES ben."Families",
  -- stored totals (recomputed in the same transaction)
  "MembersCount" int NOT NULL DEFAULT 0,
  "TotalIncome" numeric(12,2) NOT NULL DEFAULT 0 CHECK ("TotalIncome" >= 0),
  "TotalExpenses" numeric(12,2) NOT NULL DEFAULT 0 CHECK ("TotalExpenses" >= 0),
  "NetIncome" numeric(12,2) NOT NULL DEFAULT 0,
  "IncomePerCapita" numeric(12,2) NULL,
  "TotalNeedsCount" int NOT NULL DEFAULT 0,            -- needs not Cancelled
  "OpenNeedsCount" int NOT NULL DEFAULT 0,             -- needs Open/Waiting/InProgress
  "WaitingLinesCount" int NOT NULL DEFAULT 0,          -- need lines in Waiting
  "OpenNeedsOneTimeCost" numeric(12,2) NOT NULL DEFAULT 0,
  "OpenNeedsMonthlyCost" numeric(12,2) NOT NULL DEFAULT 0,
  "MonthlyIncome" numeric(12,2) NULL,                             -- kept, = TotalIncome
  "IncomeSources" varchar(300) NULL,                              -- kept
  "RegisteredOn" date NOT NULL,
  "Notes" varchar(1000) NULL,
  CONSTRAINT "CK_Families_AddressChain" CHECK (("CenterId" IS NULL OR "GovernorateId" IS NOT NULL)
                                           AND ("VillageId" IS NULL OR "CenterId" IS NOT NULL)));
CREATE INDEX ON ben."Families"("GovernorateId");
CREATE INDEX ON ben."Families"("CenterId");
CREATE INDEX ON ben."Families"("VillageId");
CREATE INDEX ON ben."Families"("Status");

-- renamed from ben."FamilyMembers"; "MemberNumber" → "BeneficiaryNumber"
CREATE TABLE ben."Beneficiaries" (
  "Id" uuid PRIMARY KEY,
  "FamilyId" uuid NOT NULL REFERENCES ben."Families",
  "BeneficiaryNumber" varchar(20) NOT NULL UNIQUE,               -- BEN_FAM_000456, values kept
  "FullNameAr" varchar(150) COLLATE ar_eg_icu NOT NULL,
  "Nickname" varchar(100) COLLATE ar_eg_icu NULL,
  "IdType" smallint NOT NULL DEFAULT 1 CHECK ("IdType" BETWEEN 1 AND 3),  -- 1 NID 2 Passport 3 Refugee card
  "NationalId" varchar(30) NULL,                                  -- required by the API; NOT NULL after cleanup
  "DateOfBirth" date NULL,                                        -- derived for IdType 1
  "Gender" smallint NULL CHECK ("Gender" IN (1,2)),              -- derived for IdType 1
  "Relation" smallint NOT NULL,
  "RelationOther" varchar(60) NULL,
  "IsHead" boolean NOT NULL DEFAULT false,
  "SocialStatusId" uuid NULL REFERENCES ben."SocialStatuses",
  "Phone" varchar(30) NULL,
  "EducationStatusId" uuid NULL REFERENCES ben."EducationStatuses",
  "EducationDetail" varchar(100) NULL,
  "WorkStatusId" uuid NULL REFERENCES ben."WorkStatuses",
  "Occupation" varchar(100) NULL,
  "HealthStatusId" uuid NULL REFERENCES ben."HealthStatuses",   -- Health permission
  "HasDisability" boolean NOT NULL DEFAULT false,                 -- Health permission
  "HealthNotes" varchar(500) NULL,                                -- Health permission
  "IsOrphan" boolean NOT NULL DEFAULT false,
  "Status" smallint NOT NULL DEFAULT 1 CHECK ("Status" BETWEEN 1 AND 3),  -- 1 Active 2 Deceased 3 Left
  "StatusDate" date NULL,
  "StatusReason" varchar(500) NULL,
  "IsWaiting" boolean NOT NULL DEFAULT false,
  "WaitingSince" date NULL,
  "WaitingReason" varchar(300) NULL,
  "RegisteredOn" date NOT NULL,
  "Notes" varchar(1000) NULL,
  CONSTRAINT "CK_Beneficiaries_Waiting" CHECK (NOT "IsWaiting" OR ("Status" = 1 AND "WaitingSince" IS NOT NULL)));
CREATE UNIQUE INDEX "UX_Beneficiaries_IdNumber" ON ben."Beneficiaries"("IdType","NationalId") WHERE "NationalId" IS NOT NULL;
CREATE UNIQUE INDEX "UX_Beneficiaries_OneHead" ON ben."Beneficiaries"("FamilyId") WHERE "IsHead" AND "Status" = 1;
CREATE INDEX ON ben."Beneficiaries"("FamilyId");
CREATE INDEX "IX_Beneficiaries_Waiting" ON ben."Beneficiaries"("WaitingSince") WHERE "IsWaiting";
```

`FamilyEvents` (unchanged), `FamilyCaseTypes` (renamed from `BeneficiaryCaseTypes`: `FamilyId`, `CaseTypeId`, PK both).

```sql
-- renamed from ben."BeneficiaryAttachments"; existing columns kept
ALTER TABLE ben."Attachments" RENAME COLUMN "BeneficiaryId" TO "FamilyId";   -- if FAM named it so; FC-A0 confirms
ALTER TABLE ben."Attachments" ADD "BeneficiaryId" uuid NULL REFERENCES ben."Beneficiaries";
CREATE INDEX ON ben."Attachments"("BeneficiaryId");
```

## 2. Lookups

Every lookup: `"Id" uuid PK, "NameAr" varchar(100) COLLATE ar_eg_icu NOT NULL, "SortOrder" int, "IsActive" boolean` — deactivate, never delete.

| Table | Extra columns / unique | Seed |
|---|---|---|
| `Governorates` | unique `NameAr` | 27 governorates |
| `Centers` | `GovernorateId` FK; unique `(GovernorateId, NameAr)` | none (owner's list) |
| `Villages` | `CenterId` FK; unique `(CenterId, NameAr)` | none (owner's list) |
| `IncomeTypes` | unique `NameAr` | عمل الأب (الزوج) · عمل الأم (الزوجة) · عمل الأبناء · معاش شئون / تضامن اجتماعي · معاش تأمينات · جمعية خيرية / زكاة · مشروع / مواشي / أراضي |
| `ExpenseTypes` | unique `NameAr` | إيجار / كهرباء / مياه / غاز / صرف · مصاريف مدارس / حضانة / دروس · كشف طبي / علاج / تحاليل / أشعة · انتقالات مرضية / جلسات · ديون / أقساط شهرية · مصاريف معيشة أخرى |
| `DocumentTypes` | unique `NameAr` | تقرير طبي · روشتة · تحاليل / أشعة · فاتورة · عرض سعر · قسيمة زواج / عقد · شهادة قيد مدرسي · أخرى |
| `SocialStatuses` (existing) | — | add missing: أعزب/عزباء · متزوج/ة · أرمل/ة · مطلق/ة · منفصل/ة |
| `CaseTypes` (existing) | — | add missing of: كفالات أسر · كفالات أيتام · عيني · طبي · تجهيز عرائس · مشاريع · غارمين |
| `Priorities`, `IncomeStatuses`, `EducationStatuses`, `WorkStatuses`, `HealthStatuses` | existing | unchanged |

## 3. Income and expenses

```sql
CREATE TABLE ben."FamilyIncomes" ("Id" uuid PRIMARY KEY,
  "FamilyId" uuid NOT NULL REFERENCES ben."Families" ON DELETE CASCADE,
  "BeneficiaryId" uuid NULL REFERENCES ben."Beneficiaries",
  "IncomeTypeId" uuid NOT NULL REFERENCES ben."IncomeTypes",
  "NeedLineId" uuid NULL REFERENCES ben."NeedLines",
  "Amount" numeric(12,2) NOT NULL CHECK ("Amount" >= 0),
  "Note" varchar(300) NULL,
  CONSTRAINT "UX_FamilyIncomes_Line" UNIQUE NULLS NOT DISTINCT ("FamilyId","BeneficiaryId","IncomeTypeId","NeedLineId"));
-- ben."FamilyExpenses": identical with "ExpenseTypeId" → ben."ExpenseTypes"
CREATE INDEX ON ben."FamilyIncomes"("BeneficiaryId");  CREATE INDEX ON ben."FamilyIncomes"("NeedLineId");
CREATE INDEX ON ben."FamilyExpenses"("BeneficiaryId"); CREATE INDEX ON ben."FamilyExpenses"("NeedLineId");
```

## 4. Needs: category tree, needs, need lines, need documents

```sql
CREATE TABLE ben."NeedCategories" ("Id" uuid PRIMARY KEY,
  "ParentId" uuid NULL REFERENCES ben."NeedCategories" ON DELETE RESTRICT,
  "NameAr" varchar(100) COLLATE ar_eg_icu NOT NULL,
  "Level" smallint NOT NULL CHECK ("Level" BETWEEN 1 AND 3),
  -- rules: set on roots only (Level 1); children inherit. CHECK keeps them null below the root.
  "Target" smallint NULL CHECK ("Target" BETWEEN 1 AND 3),               -- 1 Family 2 Beneficiary 3 Either
  "IsSensitive" boolean NOT NULL DEFAULT false,                           -- Members.Health
  "MinAge" smallint NULL CHECK ("MinAge" BETWEEN 0 AND 120),
  "SocialStatusFilter" jsonb NULL,                                        -- array of allowed SocialStatus ids
  "IsSelectable" boolean NOT NULL DEFAULT false,                          -- can be picked on a need line
  "DefaultUnit" varchar(30) COLLATE ar_eg_icu NULL,
  "DefaultUnitCost" numeric(12,2) NULL CHECK ("DefaultUnitCost" >= 0),
  "SortOrder" int NOT NULL DEFAULT 0, "IsActive" boolean NOT NULL DEFAULT true,
  CONSTRAINT "CK_NeedCategories_RootRules" CHECK (("Level" = 1 AND "Target" IS NOT NULL)
     OR ("Level" > 1 AND "Target" IS NULL AND NOT "IsSensitive" AND "MinAge" IS NULL AND "SocialStatusFilter" IS NULL)),
  CONSTRAINT "CK_NeedCategories_Parent" CHECK (("Level" = 1) = ("ParentId" IS NULL)));
CREATE UNIQUE INDEX "UX_NeedCategories_Sibling" ON ben."NeedCategories"("ParentId","NameAr") NULLS NOT DISTINCT;
CREATE INDEX ON ben."NeedCategories"("ParentId");

CREATE SEQUENCE ben.need_number_seq START 1;

CREATE TABLE ben."Needs" ("Id" uuid PRIMARY KEY,
  "NeedNumber" varchar(20) NOT NULL UNIQUE,                              -- NED_000001
  "FamilyId" uuid NOT NULL REFERENCES ben."Families" ON DELETE CASCADE,
  "BeneficiaryId" uuid NULL REFERENCES ben."Beneficiaries",             -- null = the family
  "CategoryId" uuid NOT NULL REFERENCES ben."NeedCategories",           -- a root (Level 1)
  "Status" smallint NOT NULL DEFAULT 1 CHECK ("Status" BETWEEN 1 AND 5), -- derived from lines
  "Priority" smallint NOT NULL DEFAULT 2 CHECK ("Priority" IN (1,2)),   -- 1 urgent 2 normal
  "RequestedOn" date NOT NULL,
  "OneTimeCost" numeric(12,2) NOT NULL DEFAULT 0,
  "MonthlyCost" numeric(12,2) NOT NULL DEFAULT 0,
  "LinesCount" int NOT NULL DEFAULT 0, "OpenLinesCount" int NOT NULL DEFAULT 0,
  "Notes" varchar(1000) NULL);
CREATE UNIQUE INDEX "UX_Needs_OneOpenPerRoot" ON ben."Needs"("FamilyId","BeneficiaryId","CategoryId") NULLS NOT DISTINCT
  WHERE "Status" IN (1,2,3);
CREATE INDEX ON ben."Needs"("FamilyId"); CREATE INDEX ON ben."Needs"("BeneficiaryId"); CREATE INDEX ON ben."Needs"("CategoryId","Status");

CREATE TABLE ben."NeedLines" ("Id" uuid PRIMARY KEY,
  "NeedId" uuid NOT NULL REFERENCES ben."Needs" ON DELETE CASCADE,
  "CategoryId" uuid NOT NULL REFERENCES ben."NeedCategories",           -- a selectable node under the need's root
  "Description" varchar(300) COLLATE ar_eg_icu NULL,
  "Quantity" numeric(10,2) NOT NULL DEFAULT 1 CHECK ("Quantity" > 0),
  "Unit" varchar(30) COLLATE ar_eg_icu NULL,
  "UnitCost" numeric(12,2) NOT NULL DEFAULT 0 CHECK ("UnitCost" >= 0),
  "TotalCost" numeric(12,2) NOT NULL DEFAULT 0,                          -- Quantity x UnitCost, stored
  "Frequency" smallint NOT NULL DEFAULT 1 CHECK ("Frequency" BETWEEN 1 AND 3), -- 1 OneTime 2 Monthly 3 Yearly
  "StartDate" date NULL,                                                  -- since (e.g. disease onset)
  "NeededBy" date NULL,                                                   -- e.g. wedding / operation date
  "ProviderOrPlace" varchar(150) COLLATE ar_eg_icu NULL,
  "Priority" smallint NOT NULL DEFAULT 2 CHECK ("Priority" IN (1,2)),
  "Status" smallint NOT NULL DEFAULT 1 CHECK ("Status" BETWEEN 1 AND 5), -- Open Waiting InProgress Fulfilled Cancelled
  "StatusDate" date NOT NULL, "StatusNote" varchar(300) NULL,
  "Notes" varchar(1000) NULL,
  CONSTRAINT "CK_NeedLines_Total" CHECK ("TotalCost" = round("Quantity" * "UnitCost", 2)));
CREATE INDEX ON ben."NeedLines"("NeedId"); CREATE INDEX ON ben."NeedLines"("CategoryId");
CREATE INDEX "IX_NeedLines_Waiting" ON ben."NeedLines"("StatusDate") WHERE "Status" = 2;

CREATE TABLE ben."NeedDocuments" ("Id" uuid PRIMARY KEY,
  "NeedId" uuid NOT NULL REFERENCES ben."Needs" ON DELETE CASCADE,
  "NeedLineId" uuid NULL REFERENCES ben."NeedLines" ON DELETE SET NULL,
  "AttachmentId" uuid NOT NULL REFERENCES ben."Attachments" ON DELETE CASCADE,  -- deleting the file removes the link
  "DocumentTypeId" uuid NOT NULL REFERENCES ben."DocumentTypes",
  "DocumentDate" date NULL, "Note" varchar(300) NULL,
  UNIQUE ("NeedId","AttachmentId"));
CREATE INDEX ON ben."NeedDocuments"("NeedLineId");
```

**Seed — need category tree** (rules on roots):

| Root (Level 1) | Target | Sensitive | MinAge / social | Level 2 | Level 3 (selectable, default unit / cost) |
|---|---|---|---|---|---|
| طبي | Beneficiary | ✓ | — | باطنة، قلب، عظام، مخ وأعصاب، أورام، كلى، عيون، أطفال، نساء، جراحة، أخرى | under each: علاج (علبة)، متابعة مرض مزمن (شهر)، عملية (عملية)، أشعة وتحاليل (مرة)، جلسات (جلسة)، أجهزة طبية (قطعة) |
| زواج | Beneficiary | | 16 / أعزب-عزباء | تجهيز عروسة (بند)، مساعدة زواج (مبلغ) — selectable | — |
| أجهزة | Family | | — | ثلاجة 9000، غسالة 8000، بوتاجاز 4500، فرن 3500 — selectable (قطعة) | — |
| نجارة | Family | | — | باب حمام 1800، باب غرف 2200، شباك 1500 — selectable | — |
| أثاث | Family | | — | مرتبة 1500، دولاب 5000، بطانية 400، أنبوبة 250 — selectable | — |
| صيانة | Family | | — | سقف 4000، وصلة مياه 1200، حمام 6000، أرضية 3000 — selectable | — |

Default costs are **placeholders** for the owner to set in Settings (they only prefill the line).

## 5. Housing and research

```sql
CREATE TABLE ben."FamilyHousing" ("FamilyId" uuid PRIMARY KEY REFERENCES ben."Families" ON DELETE CASCADE,
  "DwellingType" smallint NULL, "Tenure" smallint NULL,
  "FloorsCount" smallint NULL CHECK ("FloorsCount" BETWEEN 0 AND 50),
  "RoomsCount" smallint NULL CHECK ("RoomsCount" BETWEEN 0 AND 50),
  "Bathroom" smallint NULL, "Roof" smallint NULL, "Walls" smallint NULL,
  "Flooring" smallint NULL, "Paint" smallint NULL, "OverallCondition" smallint NULL,
  "Notes" varchar(500) NULL);

CREATE TABLE ben."FamilyResearch" ("FamilyId" uuid PRIMARY KEY REFERENCES ben."Families" ON DELETE CASCADE,
  "ResearcherName" varchar(150) COLLATE ar_eg_icu NULL, "ResearchDate" date NULL,
  "ResearcherOpinion" smallint NULL CHECK ("ResearcherOpinion" BETWEEN 1 AND 3),
  "AidInKind" boolean NOT NULL DEFAULT false, "AidCash" boolean NOT NULL DEFAULT false,
  "ResearcherNotes" varchar(2000) NULL,
  "ReviewerName" varchar(150) COLLATE ar_eg_icu NULL, "ReviewDate" date NULL,
  "ReviewerNotes" varchar(2000) NULL);
```

## 6. Enum values (append only)

| Enum | Values |
|---|---|
| Family `Status` | 1 نشطة · 2 قائمة انتظار · 3 موقوفة · 4 غير نشطة |
| Beneficiary `Status` | 1 نشط · 2 متوفى · 3 ترك الأسرة |
| `IdType` | 1 رقم قومي · 2 جواز سفر · 3 بطاقة لاجئ |
| `Gender` | 1 ذكر · 2 أنثى |
| `Relation` | FAM values (رب الأسرة، زوج، زوجة، ابن، ابنة، أب، أم، أخ، أخت، حفيد، حفيدة، أخرى) |
| Need line `Status` (Need status derived) | 1 مفتوح · 2 انتظار · 3 قيد التنفيذ · 4 تم · 5 ملغى |
| Need line `Frequency` | 1 مرة واحدة · 2 شهري · 3 سنوي |
| `Priority` (need, line) | 1 عاجل · 2 عادي |
| `Target` | 1 الأسرة · 2 مستفيد · 3 أيٌّ منهما |
| Housing | DwellingType 1 شقة 2 منزل 3 عشة · Tenure 1 ملك 2 إيجار 3 ورثة 4 أملاك دولة 5 مشترك · Bathroom 1 مستقل 2 مشترك 3 لا يوجد · Roof 1 خرسانة 2 خشب 3 بوص 4 بدون · Walls 1 طوب أحمر 2 بلوك 3 محارة · Flooring 1 سيراميك 2 بلاط 3 أسمنت 4 طين · Paint 1 دهان كامل 2 محارة فقط 3 بدون · Overall 1 ممتاز 2 جيد 3 متواضع 4 رديء جداً |
| `ResearcherOpinion` | 1 تستحق · 2 لا تستحق · 3 تحتاج استكمال |

## 7. Other modules (renames only)

```sql
ALTER TABLE fin."Sponsorships" RENAME COLUMN "BeneficiaryId" TO "FamilyId";
ALTER TABLE fin."Sponsorships" RENAME COLUMN "MemberId" TO "BeneficiaryId";
-- the same "BeneficiaryId" → "FamilyId" rename on: the finance payee, loans (borrower),
-- inventory distributions and returns, kitchen meal lines — FC-A0 lists every table and column
```

## 8. What the handler checks (not the database)

Address chain parents; line / need beneficiary ∈ family; the need's beneficiary vs the root's Target, MinAge and SocialStatusFilter; a need's `CategoryId` is a root and each line's `CategoryId` is a **selectable** node under that root; one open need per (family, beneficiary, root) — also the partial unique index; the need's derived status and stored costs; `NeedLineId` on income/expense lines belongs to the family (and sets the beneficiary); NID format and derived fields; family totals recomputation in the same transaction; sensitive-root visibility on every read path; tree depth ≤ 3 and no move across roots once used.
