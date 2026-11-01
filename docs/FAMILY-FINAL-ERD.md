# Families and beneficiaries: the final design (v4) — ERD, rules and requirements check

> **v4 (2026-11-01).** It replaces v3.1 and applies the needs decisions H1–H6:
> - **needs are a category tree**, with one **need** per beneficiary (or the family) per root category, collecting **need lines** with their cost, plus **need documents**;
> - the generic fields and the `MedicalNeeds` table are **removed**;
> - income and expense lines link to a **need line**.
>
> **This file is the source of truth.**
> - The DDL: `CASE-STUDY-DB-SCHEMA.md` v5.
> - The build: `FAMILY-MODULE-PLAN.md` + `FAMILY-MODULE-PROMPT.md`.
> - The UI: `FAMILY-PROTOTYPE-DS.html`.
> - The export layout: `export-samples/ملف-أسرة-BEN_000101.pdf` and `.docx`.
>
> **Organisation:** رواد للأعمال الخيرية. The logo is the web app's `public/brand/rowad-mark.png` (and `rowad-logo.png`).

---

## 1. Requirements check (everything asked for in this design thread)

| # | Requirement | Where it is delivered | ✓ |
|---|---|---|---|
| R1 | Add the case-study form's information (`استمارة بحث حالة`) to the beneficiaries module | §2: every field is mapped | ✓ |
| R2 | **No case-study record and no workflow**: extra information only | no `CaseStudies` table; `FamilyResearch` is information on the family | ✓ |
| R3 | **A standard address:** governorate, centre, village, address | `Governorates` → `Centers` → `Villages` (lists) + `Families.Address` (detail); the chain is checked | ✓ |
| R4 | **Explain each table:** what and why | §5 | ✓ |
| R5 | **Income → IncomeType, Outcome → OutcomeType**, with the beneficiary id on both | `IncomeTypes`/`FamilyIncomes`, `ExpenseTypes`/`FamilyExpenses` (outcome = expense), with `BeneficiaryId` on both (+ `FamilyId` for household lines) | ✓ |
| R6 | **Connect income and outcome with the needs** | `FamilyIncomes.NeedLineId` and `FamilyExpenses.NeedLineId` (optional) | ✓ |
| R7 | **A waiting status,** because a beneficiary's need may not be available now | `Beneficiaries.IsWaiting`; `Families.Status = Waiting`; `NeedLines.Status = Waiting`; a waiting prompt; the waiting-list page | ✓ |
| R8 | **Family 1 → N beneficiaries,** each referencing `FamilyId`, with the **family relation** on the beneficiary | `Beneficiaries.FamilyId` (required), `Relation`, `RelationOther` | ✓ |
| R9 | **A column on the beneficiary to identify the head** | `Beneficiaries.IsHead`, one active head per family (unique index) | ✓ |
| R10 | **The national ID is required,** to get the date of birth and the age | required and validated; `DateOfBirth` and `Gender` derived; age computed on read; `IdType` for non-Egyptians | ✓ |
| R11 | **Family-wide information on the family** (total needs, family status…); **personal information on the beneficiary** (social status is personal) | §3.1 split table; `Families` stored totals; `Beneficiaries.SocialStatusId` | ✓ |
| R12 | **Create the family and the first beneficiary in one request or form** | `POST /api/families { family, head }`, one transaction; the form «تسجيل أسرة جديدة» | ✓ |
| R13 | **A prototype in the app's design system** | `FAMILY-PROTOTYPE-DS.html` (design v2 tokens, Rowad brand) | ✓ |
| R14 | **All the family information as a PDF or Word file with the company logo,** taken from the frontend | the export endpoint (dossier + form, PDF + DOCX); the logo copied byte-for-byte from `association_web/public/brand` | ✓ |
| R15 | **Needs:** a hierarchical category; a need that collects all need lines of one category with their cost; common columns that fit most categories; need documents; instead of medical + generic needs | `NeedCategories` (tree), `Needs`, `NeedLines`, `NeedDocuments` + `DocumentTypes`; medical = a sensitive root of the tree | ✓ |

**Decisions applied:**
- **R1 (FAM in production?):** to confirm in FC-A0.
- **E1:** `IdType`, yes.
- **W2:** Waiting does not block aid.
- **S1:** marital status merged into social status.
- **C1:** case classification on the family.
- **N5:** marriage needs from age 16.
- **D3:** no seeded centres or villages.
- **D4:** `MonthlyIncome` = `TotalIncome`.
- **D6:** the governorate is required on create only.
- **Export D1–D7:** the embedded logo; the QuestPDF Community licence; Arial in DOCX; no cover page; Deceased/Left included and marked; cancelled lines included, last; no ZIP export yet.
- **H1–H6:** yes.

---

## 2. Every field of the form → the model

| Form section | Field | Delivered as |
|---|---|---|
| البيانات الأولية | اسم الحالة / اسم الشهرة / الهاتف | `Families.NameAr` + the head's name / `Beneficiaries.Nickname` / `Families.Phone` |
| | المحافظة / المركز / القرية / العنوان | `Families.GovernorateId` / `CenterId` / `VillageId` / `Address` |
| أفراد الأسرة | الاسم، الصلة، الحالة الاجتماعية، التعليم، المهنة، الرقم القومي | `Beneficiaries`: `FullNameAr`, `Relation`/`IsHead`, `SocialStatusId`, `EducationStatusId`/`EducationDetail`, `WorkStatusId`/`Occupation`, `IdType`/`NationalId` |
| الدخل والمصروفات | 7 income + 6 expense lines, totals | `IncomeTypes`/`FamilyIncomes`, `ExpenseTypes`/`FamilyExpenses`; `Families.TotalIncome`/`TotalExpenses` |
| | بنك الطعام، التموين، عدد الأفراد، صافي الدخل | `Families.BenefitsFromFoodBank`, `HasRationCard`, `MembersCount`, `NetIncome` (+ `IncomePerCapita`) |
| الاحتياج الطبي | الاسم، نوع المرض، تاريخ المرض، التخصص، تقرير طبي؟ | need for the beneficiary under root **طبي**; line `Description`, `StartDate`; specialty = tree level 2; a need document of type «تقرير طبي» |
| حالات الزواج | الاسم، السن، الحالة الاجتماعية، ميعاد الزواج، المساعدات المطلوبة | need under root **زواج** (age ≥ 16, single); age and social status from the beneficiary; line `NeededBy`; the lines (each item with its cost) |
| وصف السكن | 10 housing fields | `FamilyHousing` |
| الاحتياجات | أجهزة، نجارة، أثاث، صيانة (16 items) | roots with their leaves; lines with quantity and cost |
| | تصنيف الخدمة (7) | `FamilyCaseTypes` (missing case types seeded) |
| التوصية والرأي | opinion, aid type, notes, names, dates | `FamilyResearch` |

---

## 3. Design

### 3.1 Family vs beneficiary

| On `Families` (the household) | On `Beneficiaries` (the person) |
|---|---|
| number, name, contact phone, standard address, priority, case classification, income status, declared size, food bank, ration card, **status** (Active · Waiting · Suspended · Inactive), merged into, housing, research, **stored totals** (members, income, expenses, net, per person, total/open needs, waiting lines, one-time and monthly needs cost) | family, number, name, nickname, ID type + **required** national ID → date of birth, gender (age computed), relation, **IsHead**, **social status**, education, work, health summary (Health permission), orphan, own phone, status (Active · Deceased · Left), **IsWaiting** (+ since, reason) |

Lines, needs and attachments belong to the family, and may name one beneficiary.

### 3.2 The ERD

```mermaid
erDiagram
    Families ||--|{ Beneficiaries : "has (one IsHead)"
    Families |o--o| Families : "MergedIntoId"
    Families ||--o{ FamilyEvents : history
    Governorates ||--o{ Centers : has
    Centers ||--o{ Villages : has
    Governorates ||--o{ Families : address
    Centers ||--o{ Families : address
    Villages ||--o{ Families : address
    Priorities ||--o{ Families : priority
    IncomeStatuses ||--o{ Families : "income status"
    Families ||--o{ FamilyCaseTypes : classified
    CaseTypes ||--o{ FamilyCaseTypes : "case type"
    Families ||--o| FamilyHousing : home
    Families ||--o| FamilyResearch : visit
    Families ||--o{ Attachments : has
    Beneficiaries |o--o{ Attachments : about
    SocialStatuses ||--o{ Beneficiaries : "social status"
    EducationStatuses ||--o{ Beneficiaries : education
    WorkStatuses ||--o{ Beneficiaries : work
    HealthStatuses ||--o{ Beneficiaries : health

    Families ||--o{ FamilyIncomes : has
    Beneficiaries |o--o{ FamilyIncomes : "earned by"
    IncomeTypes ||--o{ FamilyIncomes : type
    NeedLines |o--o{ FamilyIncomes : "covers"
    Families ||--o{ FamilyExpenses : has
    Beneficiaries |o--o{ FamilyExpenses : "spent on"
    ExpenseTypes ||--o{ FamilyExpenses : type
    NeedLines |o--o{ FamilyExpenses : "paid for"

    NeedCategories |o--o{ NeedCategories : "parent / children"
    NeedCategories ||--o{ Needs : "root category"
    NeedCategories ||--o{ NeedLines : "item"
    Families ||--o{ Needs : has
    Beneficiaries |o--o{ Needs : for
    Needs ||--|{ NeedLines : collects
    Needs ||--o{ NeedDocuments : documents
    NeedLines |o--o{ NeedDocuments : "about line"
    Attachments ||--o{ NeedDocuments : file
    DocumentTypes ||--o{ NeedDocuments : type

    Families {
        uuid Id PK
        string FamilyNumber UK "BEN_ (kept)"
        string NameAr
        string Phone
        uuid GovernorateId FK
        uuid CenterId FK
        uuid VillageId FK
        string Address "detail"
        uuid PriorityId FK
        uuid IncomeStatusId FK
        int DeclaredHouseholdSize
        bool BenefitsFromFoodBank
        bool HasRationCard
        smallint Status "Active Waiting Suspended Inactive"
        date StatusSince
        string StatusReason
        uuid MergedIntoId FK
        int MembersCount "stored"
        decimal TotalIncome "stored"
        decimal TotalExpenses "stored"
        decimal NetIncome "stored"
        decimal IncomePerCapita "stored"
        int TotalNeedsCount "stored"
        int OpenNeedsCount "stored"
        int WaitingLinesCount "stored"
        decimal OpenNeedsOneTimeCost "stored"
        decimal OpenNeedsMonthlyCost "stored"
        decimal MonthlyIncome "kept = TotalIncome"
        string IncomeSources "kept"
        date RegisteredOn
        string Notes
    }
    Beneficiaries {
        uuid Id PK
        uuid FamilyId FK
        string BeneficiaryNumber UK "BEN_FAM_ (kept)"
        string FullNameAr
        string Nickname
        smallint IdType
        string NationalId UK "with IdType"
        date DateOfBirth "derived"
        smallint Gender "derived"
        smallint Relation
        string RelationOther
        bool IsHead
        uuid SocialStatusId FK
        string Phone
        uuid EducationStatusId FK
        string EducationDetail
        uuid WorkStatusId FK
        string Occupation
        uuid HealthStatusId FK "Health"
        bool HasDisability "Health"
        string HealthNotes "Health"
        bool IsOrphan
        smallint Status "Active Deceased Left"
        date StatusDate
        string StatusReason
        bool IsWaiting
        date WaitingSince
        string WaitingReason
        date RegisteredOn
        string Notes
    }
    FamilyIncomes {
        uuid Id PK
        uuid FamilyId FK
        uuid BeneficiaryId FK "optional"
        uuid IncomeTypeId FK
        uuid NeedLineId FK "optional"
        decimal Amount "monthly"
        string Note
    }
    FamilyExpenses {
        uuid Id PK
        uuid FamilyId FK
        uuid BeneficiaryId FK "optional"
        uuid ExpenseTypeId FK
        uuid NeedLineId FK "optional"
        decimal Amount "monthly"
        string Note
    }
    NeedCategories {
        uuid Id PK
        uuid ParentId FK "null = root"
        string NameAr
        smallint Level "1..3"
        smallint Target "root: Family Beneficiary Either"
        bool IsSensitive "root: Health"
        smallint MinAge "root"
        jsonb SocialStatusFilter "root"
        bool IsSelectable "pickable on a line"
        string DefaultUnit
        decimal DefaultUnitCost
        int SortOrder
        bool IsActive
    }
    Needs {
        uuid Id PK
        string NeedNumber UK "NED_"
        uuid FamilyId FK
        uuid BeneficiaryId FK "null = family"
        uuid CategoryId FK "root"
        smallint Status "derived from lines"
        smallint Priority
        date RequestedOn
        decimal OneTimeCost "stored"
        decimal MonthlyCost "stored"
        int LinesCount "stored"
        int OpenLinesCount "stored"
        string Notes
    }
    NeedLines {
        uuid Id PK
        uuid NeedId FK
        uuid CategoryId FK "selectable node under the root"
        string Description
        decimal Quantity
        string Unit
        decimal UnitCost
        decimal TotalCost "stored"
        smallint Frequency "OneTime Monthly Yearly"
        date StartDate "since"
        date NeededBy
        string ProviderOrPlace
        smallint Priority
        smallint Status "Open Waiting InProgress Fulfilled Cancelled"
        date StatusDate
        string StatusNote
        string Notes
    }
    NeedDocuments {
        uuid Id PK
        uuid NeedId FK
        uuid NeedLineId FK "optional"
        uuid AttachmentId FK
        uuid DocumentTypeId FK
        date DocumentDate
        string Note
    }
    Attachments {
        uuid Id PK
        uuid FamilyId FK
        uuid BeneficiaryId FK "optional"
        string Title
        string FileName
        string ContentType
        bigint SizeBytes
        string StoragePath
    }
    FamilyHousing {
        uuid FamilyId PK
        smallint DwellingType
        smallint Tenure
        smallint FloorsCount
        smallint RoomsCount
        smallint Bathroom
        smallint Roof
        smallint Walls
        smallint Flooring
        smallint Paint
        smallint OverallCondition
        string Notes
    }
    FamilyResearch {
        uuid FamilyId PK
        string ResearcherName
        date ResearchDate
        smallint ResearcherOpinion
        bool AidInKind
        bool AidCash
        string ResearcherNotes
        string ReviewerName
        date ReviewDate
        string ReviewerNotes
    }
```

**Lookups** (all have `Id`, `NameAr`, `SortOrder`, `IsActive`; deactivate, never delete):
- `Governorates` (27, seeded), `Centers`, `Villages`;
- `Priorities`, `IncomeStatuses`, `CaseTypes`;
- `SocialStatuses` (+ the marital values), `EducationStatuses`, `WorkStatuses`, `HealthStatuses`;
- `IncomeTypes` (7), `ExpenseTypes` (6), `DocumentTypes` (8).

**Other modules:**
- `fin.Sponsorships`: `FamilyId` and `BeneficiaryId?`;
- the payee, the borrower, distributions and returns, meal lines: `FamilyId`.

These are renamed from `BeneficiaryId` and `MemberId`; no data moves.

---

## 4. Rules

### Identity and the family
1. **Registering:** `POST /api/families {family, head}` creates both in one transaction (`IsHead`, `Relation = رب الأسرة`). More people: `POST /api/families/{id}/beneficiaries`.
2. **Head:** one active head per active family. Head change, split, merge and move are unchanged from FAM.
3. **National ID (`IdType` 1):**
   - required, normalised, 14 digits, the century digit 2 or 3, a real date that isn't in the future;
   - `DateOfBirth` and `Gender` are derived and read-only; the age is computed on read;
   - unique `(IdType, NationalId)` across all beneficiaries (409 with the FAM message);
   - invalid = error.

   **Types 2/3:** the number is required, and the date of birth and gender are typed.

   **Old incomplete rows** are kept, flagged, and must be completed on their next edit.
4. **Address:** each level must belong to its parent (400); a lower level needs its parent (a DB check); the governorate is required on create; inactive values are refused on new writes.

### Money
5. **Lines:** `FamilyId` is required. `BeneficiaryId` and `NeedLineId` are optional and must belong to the family; a need line that belongs to a person sets the line's beneficiary. Unique `(FamilyId, BeneficiaryId, TypeId, NeedLineId)`, nulls counted as equal.
6. **Totals on `Families`** are recomputed in the same transaction on any change to: lines, needs, need lines, a beneficiary's status, membership. Deceased and Left beneficiaries are excluded. `MonthlyIncome` = `TotalIncome`.

### Needs
7. **The tree:**
   - at most 3 levels;
   - the rules (Target, IsSensitive, MinAge, SocialStatusFilter) are set on the root, and children inherit them;
   - a node with lines can only be deactivated;
   - it can't move to another root once used;
   - names are unique among siblings.
8. **A need** = one root for one beneficiary, or for the family when the root's Target is Family (Either: optional).
   - **At most one open need** per (family, beneficiary, root): a partial unique index over Open, Waiting and InProgress.
   - «إضافة بند احتياج» adds to the open need, or creates it (`NED_` number).
   - The Target, MinAge and SocialStatusFilter rules are checked against the beneficiary.
9. **A line:**
   - its category must be a **selectable** node under the need's root;
   - `TotalCost = Quantity × UnitCost` (stored);
   - `UnitCost` and `Unit` default from the node;
   - Quantity > 0, UnitCost ≥ 0.
10. **Line status** (Open, Waiting, InProgress, Fulfilled, Cancelled). The **need's status is derived:**
    - any Open or InProgress line → Open;
    - otherwise any Waiting line → Waiting;
    - all Cancelled → Cancelled;
    - otherwise → Fulfilled.

    Fulfilled and Cancelled lines are locked except their notes.
11. **Costs:**
    - `Needs.OneTimeCost` is the sum of open one-time lines;
    - `Needs.MonthlyCost` is the open monthly lines plus yearly lines ÷ 12;
    - the family stores the sums, plus `TotalNeedsCount`, `OpenNeedsCount` and `WaitingLinesCount`.
12. **Waiting:** setting a line to Waiting **asks** whether to mark the person (`IsWaiting`) and/or the family (`Status = Waiting`). Nothing is changed automatically. The waiting-list page shows families, beneficiaries and need lines, ordered by priority and then by date. Waiting doesn't block aid; Suspended warns in the aid pickers; Inactive is refused.
13. **Sensitive root (طبي):** the need, its lines, its documents and any link from income or expense lines are visible **only with `Members.Health`**, on every path (lists, filters, counts' labels, CSV, search, export). Amounts still count in the totals.
14. **Documents:**
    - uploaded through the existing attachment endpoint, which stores the file in `Attachments` with the need's family and beneficiary;
    - `NeedDocuments` links the attachment to the need (and optionally one line) with a type;
    - deleting the attachment removes the link.
15. **Moves and death:**
    - a person's lines, open needs (with their lines and documents) and attachments move with them;
    - both families are recomputed;
    - on death or leaving, the person's open lines are cancelled («وفاة / ترك الأسرة») and `IsWaiting` is cleared.
16. **Delete:**
    - a line, only when it is Open and nothing links to it (an income or expense line, or a document); the need is deleted with its last line;
    - otherwise, cancel it;
    - the family delete (BS-A4) cascades everything and includes it in the audit snapshot.

### Export
17. **The export** (`GET /api/families/{id}/export?format=pdf|docx&template=dossier|form&sections=`):
    - permission `Inventory.Beneficiaries.Export` (new);
    - Health data only with `Members.Health`;
    - a number `EXP-YYYY-NNNNNN` and an audit row; nothing is stored;
    - the Rowad logo and name on every page.

    **Needs** print grouped by need, with their lines and costs and the list of their documents. Medical needs are printed separately, with Health only.

---

## 5. Every table: what and why

| Table | What | Why |
|---|---|---|
| `Families` | the household and its stored totals | one home, one status, fast list filters and sorting |
| `Beneficiaries` | one person | all personal data in one place, nothing duplicated on the family |
| `FamilyEvents` | head changes, splits, merges, moves | the structure's history |
| `FamilyCaseTypes` | the service classification | the form's «تصنيف الخدمة» |
| `FamilyHousing` | the home's description | the form's «وصف السكن», optional and wide |
| `FamilyResearch` | the researcher's and reviewer's section | information only; blocks nothing |
| `Attachments` | every file of the family or a person | one store, one permission, one audit trail |
| `Governorates` / `Centers` / `Villages` | the standard address | one spelling, cascading pickers, reliable filters |
| `IncomeTypes` / `ExpenseTypes` | the kinds of income and outcome | new kinds without a migration |
| `FamilyIncomes` / `FamilyExpenses` | monthly amounts, for the family or one person, optionally for a need line | per-person income, household costs, and what an expense pays for |
| `NeedCategories` | the needs tree (root → specialty or group → item), with the rules on the root | new kinds of need from Settings; reports at any level; medical specialties are just level 2 |
| `Needs` | one per (person or family, root category) | groups everything of one kind with its total cost; status derived |
| `NeedLines` | each item: description, quantity × unit cost, frequency, dates, place, status | the same columns fit every category; waiting per item |
| `NeedDocuments` + `DocumentTypes` | reports, prescriptions, invoices and quotes, linked to a need or line | the evidence behind a need, typed so the form can show «تقرير طبي؟» |
| the other lookups | as before | — |

---

## 6. What was removed, and why nothing is lost

| Removed (v3) | Replaced by |
|---|---|
| `NeedTypes` | the selectable leaves of the tree |
| `NeedFields` + `Needs.Details` (jsonb) | the common line columns + `Notes` (H6) |
| `MedicalNeeds` + `MedicalSpecialties` | root «طبي» (sensitive) → specialty → item; disease = `Description`; onset = `StartDate`; chronic = a Monthly line under «متابعة مرض مزمن»; place = `ProviderOrPlace`; report = a «تقرير طبي» document |
| `Needs.EstimatedCost`, `Quantity`, `ExpectedDate` | line `Quantity`, `UnitCost`, `TotalCost`, `NeededBy` |
| `FamilyIncomes/Expenses.NeedId` | `NeedLineId` |

None of these were built yet (they belonged to the FC plan), so **no data migration is needed for them**.
