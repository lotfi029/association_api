# Families, beneficiaries, case-study data, needs and export — the master plan

> **One plan for the whole change.** It replaces `CASE-STUDY-FORM-PLAN.md` v4 and `FAMILY-EXPORT-PLAN.md`; both are now history.
>
> **Sources of truth:**
> - `FAMILY-FINAL-ERD.md` **v4**: the design, the rules and the requirements check;
> - `CASE-STUDY-DB-SCHEMA.md` **v5**: the DDL;
> - `FAMILY-PROTOTYPE-DS.html`: the UI, in the design system;
> - `export-samples/ملف-أسرة-BEN_000101.pdf` and `.docx`: the export layout;
> - `case-study-form.docx`: the paper form.
>
> **Prompts:** `FAMILY-MODULE-PROMPT.md`.

---

## 1. Scope

| Area | What is built |
|---|---|
| **Model** | `Families` (the household) + `Beneficiaries` (the person, `FamilyId`, `Relation`, `IsHead`) |
| **Registering** | the family and its head in **one request / one form** |
| **Identity** | `IdType` + a **required** national ID; date of birth and gender derived; age computed |
| **Statuses** | family Active · Waiting · Suspended · Inactive; beneficiary Active · Deceased · Left + `IsWaiting`; need line Open · Waiting · InProgress · Fulfilled · Cancelled; a waiting-list page |
| **Case-study data** | the standard address; housing; research (information only); food bank and ration card; case classification |
| **Money** | income and outcome (expense) lines by type, per family / per beneficiary, linkable to a need line; stored family totals |
| **Needs** | a category **tree** (rules on the root); **needs** (one per person-or-family per root); **need lines** with cost; **need documents**; medical = a sensitive root |
| **Export** | the full family file and the case-study form, as **PDF or Word**, with the **Rowad** logo and name |
| **Web** | everything in the design system, as in the prototype |

**Out of scope:**
- a visit history or an approval workflow;
- linking a need line to the distribution or sponsorship that fulfilled it;
- per-category custom questions;
- a ZIP export of several families;
- a Settings upload for the logo.

## 2. Decisions applied

| Area | Decisions |
|---|---|
| **Model** | R1: FAM's production status is confirmed in FC-A0; the plan works either way (§7). E1: `IdType`, yes. S1: marital status → the person's social status. C1: case classification on the family. |
| **Waiting** | W2: Waiting doesn't block aid. W3: waiting is never set automatically; the app asks. |
| **Address** | D3: no seeded centres or villages; FC-A0 proposes a list from the old addresses. D6: the governorate is required on create only. |
| **Money** | D4: `MonthlyIncome` = `TotalIncome`. |
| **Needs** | N5: marriage needs from age 16. H1–H6: the tree; medical tree 3 levels; line status with the need's status derived; one open need per (family, person, root); documents through `Attachments`; free notes instead of custom questions. |
| **Export** | D1: the logo is copied byte-for-byte from `association_web/public/brand`. D2: QuestPDF Community licence. D3: Arial in DOCX. D4: no cover page. D5: Deceased/Left included and marked. D6: cancelled lines included, listed last. D7: no ZIP export yet. |

---

## 3. Migrations (beneficiary data is protected)

| Migration | Session | Contents | Proof |
|---|---|---|---|
| `FamilyRenameV1` | FC-A1 | see below | see below |
| `FamilyCaseDataV1` | FC-A2 | see below | see below |
| `ExportNumberSeqV1` | EX-A1 | `ben.export_number_seq` | none needed |

**`FamilyRenameV1` contents:**
- **Renames:**
  - `ben.Beneficiaries` → `Families` (`BeneficiaryNumber` → `FamilyNumber`);
  - `ben.FamilyMembers` → `Beneficiaries` (`MemberNumber` → `BeneficiaryNumber`);
  - `BeneficiaryCaseTypes` → `FamilyCaseTypes`;
  - `BeneficiaryAttachments` → `Attachments` (+ `BeneficiaryId`);
  - in Finance, Inventory and Kitchen: `BeneficiaryId` → `FamilyId`, and the sponsorship `MemberId` → `BeneficiaryId`.
- **Social status:** each family's `SocialStatusId` is copied to its head; then a CSV backup, then the column is dropped.
- **Status:** `IsActive = false` → `Status = Inactive` (proved, then `IsActive` dropped).
- **New columns:** `IdType` = 1 on every existing row; `IsWaiting`; the family `Status`, `StatusSince` and `StatusReason`.
- **Seeds:** the marital values in `SocialStatuses`; the missing case types.

**`FamilyCaseDataV1` contents (additive):**
- the address lookups and the family address columns;
- `FamilyHousing` and `FamilyResearch`;
- `IncomeTypes`, `ExpenseTypes`, `FamilyIncomes` and `FamilyExpenses`;
- `NeedCategories` (seeded tree), `need_number_seq`, `Needs`, `NeedLines`, `DocumentTypes` (seeded) and `NeedDocuments`;
- the family totals columns.

**Proofs, for every migration:**
- `pg_dump -Fc` first;
- count + md5 of every kept column of `Families`, `Beneficiaries`, `FamilyCaseTypes` and `Attachments`, before and after;
- `EXCEPT` both ways = 0;
- for the rename: cross-module row counts per table, unchanged;
- for the case data: `MonthlyIncome` unchanged;
- `Down` reverses only its own changes.

---

## 4. API (`accosiation_api`, module Beneficiaries + BuildingBlocks.Documents)

| Area | Endpoints |
|---|---|
| **Families** | `GET /api/families` (filters below); `GET/PUT /api/families/{id}`; `POST /api/families {family, head}`; `POST /api/families/{id}/status` |
| **Beneficiaries** | `GET/POST /api/families/{id}/beneficiaries`; `GET/PUT /api/beneficiaries/{id}`; `POST …/{id}/status`; `POST …/{id}/waiting` |
| **Restructure** | the FAM endpoints, under `/api/families/{id}/…` |
| **Aliases** | the old family routes `/api/beneficiaries/{familyId}…`, kept for one release |
| **Money** | `GET/PUT /api/families/{id}/incomes` and `/expenses` (replace the list; each line `{beneficiaryId?, typeId, needLineId?, amount, note}`) |
| **Housing / research** | `GET/PUT /api/families/{id}/housing`, `/research` |
| **Needs** | `GET /api/families/{id}/needs?rootId&beneficiaryId&status`. `POST /api/families/{id}/need-lines` `{rootId, beneficiaryId?, categoryId, description, quantity, unit, unitCost, frequency, startDate, neededBy, providerOrPlace, priority, status, notes}` → adds to the open need or creates it; returns `{needId, needNumber, created}`. `PUT /api/need-lines/{id}`; `POST /api/need-lines/{id}/status {status, note, markBeneficiaryWaiting?, markFamilyWaiting?}`; `DELETE /api/need-lines/{id}`; `PUT /api/needs/{id}` (priority, notes) |
| **Need documents** | `POST /api/needs/{id}/documents` (multipart: file + `documentTypeId`, `needLineId?`, `documentDate`, `note`), which stores through the attachment pipeline; `DELETE /api/needs/{id}/documents/{docId}` |
| **Waiting list** | `GET /api/waiting-list?kind=family\|beneficiary\|line&…` |
| **Settings** | CRUD for governorates, centres (`?governorateId`), villages (`?centerId`), income types, expense types, document types; **need categories:** `GET /api/need-categories/tree`, `POST` (root or child), `PUT /{id}`, `POST /{id}/active` |
| **Export** | `GET /api/families/{id}/export?format=pdf\|docx&template=dossier\|form&sections=`; `GET /api/families/export/blank-form?format=` |

**Family list filters:**
- **address:** governorate, centre, village, «بدون عنوان موحّد»;
- **status and identity:** status, priority, case type, «بيانات هوية ناقصة»;
- **money:** net income range, income per person range;
- **research and needs:** researcher opinion, need root / category, has open needs, has waiting lines, has an open marriage need;
- search on any beneficiary's name, nickname, national ID or number;
- sort: priority, net income, open needs cost.

**Permissions:**
- **new: `Inventory.Beneficiaries.Export` only.**
- The existing codes cover everything else: `Inventory.Beneficiaries.*` for data and needs, `Members.Health` for sensitive data, and the lookup permission (Admin) for Settings and the tree.
- Quote the catalog count before and after.

---

## 5. Web (`association_web`)

Reproduce **`FAMILY-PROTOTYPE-DS.html`**, using the design tokens and the existing `ui/` components:

- **Shell:** «الأسر والمستفيدون» and «قائمة الانتظار» (with a badge) under the families group; the routes `/families` and `/waiting-list`; `/beneficiaries/*` redirects.
- **Families list:** stat cards; a filter bar; the table (avatar, number, head + national ID, address, members, net, per person, open needs, status pills); numbered pages.
- **«تسجيل أسرة جديدة»:**
  - the family part (shared address block, priority, income status, food bank, ration card, case types) and the head part (person fields);
  - the national ID shows the date of birth, age and gender as you type;
  - one request.
- **Family page:**
  - the header: avatar, name, status pill, address line, «تغيير حالة الأسرة», the «تصدير» menu;
  - the stat cards;
  - **tabs:** البيانات العامة · المستفيدون · الدخل والمصروفات · **الاحتياجات** · السكن · رأي الباحث والمراجع · المرفقات · سجل الأسرة.
- **«الاحتياجات» tab:**
  - one card per need: root, for whom, `NED_`, status, one-time and monthly cost, lines open / total, «+ بند», «+ مستند»;
  - the lines table with a status select per line;
  - the document chips;
  - «إضافة بند احتياج» drawer: root → beneficiary (only eligible people, with the reason shown for the excluded ones) → item (grouped by level 2) → the common fields, with the unit and cost prefilled;
  - choosing Waiting opens the waiting prompt.
- **«الدخل والمصروفات»:** two lists grouped by person and «الأسرة»; «مرتبط ببند احتياج»; live totals.
- **Waiting list page:** families, beneficiaries, need lines, with days waited.
- **Settings → الأسر:**
  - the address lists, income and expense types, document types;
  - **the needs tree:** expand and collapse; select a node to see its inherited rules and children; add a root (with its rules) or a child (unit, default cost, selectable).
- **Health:** without `Members.Health`, no medical root, need, line, document or link is requested or shown («n احتياج طبي مخفي»).
- **The print view:** the prototype's «طباعة الاستمارة» tab is **replaced by the server export** (§6). The prototype tab is only the layout reference for the `form` template.

## 6. Export (server)

| Item | Decision |
|---|---|
| **Building block** | `BuildingBlocks.Documents`: the Rowad logo files copied byte-for-byte from the web app (record the SHA-256 of each); Tajawal and Inter TTF (OFL); `OrganizationBranding` (`Organization:Name = رواد للأعمال الخيرية`, address, phone, registration number); `ArabicFormat`; PDF blocks (QuestPDF); DOCX builder + `BidiRuns` (OpenXML, Arial) |
| **Dossier** | the 10 sections of `export-samples`, in their order (listed below) |
| **Form template** | the paper form's 7 sections, filled from the data, and a blank version: the medical table from lines under طبي; the marriage table from the زواج need; the checkboxes from open lines under the 4 household roots; «تصنيف الخدمة» from the case types |
| **Rules** | `Inventory.Beneficiaries.Export`; Health only with `Members.Health`; `EXP-YYYY-NNNNNN` printed on the file and audited; nothing stored; `Cache-Control: no-store`; an RFC 5987 file name; under 2 s for a large family; generated inside the production Docker image |

**The dossier's 10 sections:**
1. family data;
2. beneficiaries, including Deceased and Left, marked;
3. income and outcome, with totals;
4. **needs, grouped by need**, with their lines, costs and documents;
5. medical needs (Health only);
6. housing;
7. research, with signature lines;
8. an aid summary (`IFamilyUsageProbe`);
9. attachments, including the need documents with their `NED_`;
10. the family history.

Every page has the logo header and «سري · BEN · EXP · صفحة X من Y».

## 7. Sessions

| # | Session | Repo | Depends on |
|---|---|---|---|
| 1 | **FC-A0**: reconnaissance for everything (including the export) | both, read only | — |
| 2 | **FC-A1**: rename, registration, identity, statuses (`FamilyRenameV1`) | api | FC-A0 + the owner's answers |
| 3 | **FC-W0**: follow the rename; registration; identity; statuses | web | FC-A1 |
| 4 | **FC-A2**: case data and money (`FamilyCaseDataV1` creates **all** new tables) | api | FC-A1 |
| 5 | **FC-A3**: needs (tree, needs, lines, documents, waiting, health, lifecycle) | api | FC-A2 |
| 6 | **FC-W1**: Settings (lookups + tree), address, money, housing, research | web | FC-A3, FC-W0 |
| 7 | **FC-W2**: needs UI, waiting list, family list | web | FC-W1 |
| 8 | **EX-A1**: Documents building block + PDF dossier + endpoint | api | FC-A3 |
| 9 | **EX-A2**: DOCX + the form template + blank form + Docker | api | EX-A1 |
| 10 | **EX-W1**: the «تصدير» menu | web | EX-A2, FC-W2 |
| 11 | **REL**: the coupled release | both | all |

**If FAM is already in production,** FC-A1 + FC-W0 ship first as their own coupled release (the rename touches every module). The rest follows as a second release.

## 8. Gates (every session)

- **API:** `dotnet build -warnaserror`, format check, resx check (0 missing), ledger check, no pending model changes (besides the session's own migration), the existing suites (fam, bs, fin5, plus each module touched) and the session's suite.
- **Web:** `ng lint`, the production build (no Google access), all specs, axe (0 serious issues), the responsive sweep at 390 / 768 / 1440 (no horizontal page scroll), w12 for all roles (0 × 403, no GUIDs on screen), and the session's e2e.
- **Every session:** PROGRESS `## <session>` with every proof quoted; one commit; push; a draft PR; the CI result. **Never** merge, push master, widen a permission or save credentials.

## 9. Acceptance (the release is accepted when all of these hold on production)

1. Existing families appear with their head and members. Counts and checksums are unchanged, and every head has its social status.
2. A new family and its head are registered in one step. An invalid national ID is refused; the age is right.
3. Address cascade; housing; research; income per person and net income are correct for the sample family (−500 / −100).
4. Needs:
   - a medical need with 2 lines and a report document;
   - a marriage need refused for a married or under-16 person;
   - a fridge line set to Waiting → the prompt → the family on the waiting list;
   - a second appliance line joins the same open need.
5. A user without Health sees no medical data anywhere, including the export.
6. The PDF and Word export of the sample family match `export-samples`, with the Rowad logo on every page. The audit shows the export number.
7. The Accountant and the Storekeeper work as before (0 × 403), and their pickers say «أسرة».
