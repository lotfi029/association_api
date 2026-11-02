# Families run — report (FC A0 → Z, one session)

Run on 2026-11-01 in the cloud container, branch `claude/zen-tesla-fhzde4` in both repos, from
`FAMILY-MODULE-ONE-SESSION-PROMPT.md` / `-PLAN.md` with the owner's review F1–F12. Specification: `FAMILY-MODULE-PLAN.md`,
`FAMILY-FINAL-ERD.md` v4, `CASE-STUDY-DB-SCHEMA.md` v5, `FAMILY-PROTOTYPE-DS.html`, the BEN_000101 export samples.
State, decisions and deviations: `docs/RUN-STATE.md`. Release: `docs/FAMILY-RELEASE-RUNBOOK.md`.

**Pull requests (draft, not merged):** API https://github.com/lotfi029/association_api/pull/36 ·
web https://github.com/lotfi029/association_web/pull/22.

## 1. Phases

| Phase | Repo | Commit | Time (local) | What |
|---|---|---|---|---|
| A0 | API (docs) | `ec1fc0a` | 15:45–16:06 | reconnaissance: FAM in production (P1 → split release), rename impact, address seed proposal, RUN-STATE |
| A1 | API | `6c4bf2c` (+ `809361e`) | 16:06–17:20 | `FamilyRenameV1` ×4, one-request registration, identity, family/person statuses, aliases, audit names (F2) |
| W1 | web | `f246246` | 17:20–18:18 | the rename on the web, one-form registration, live identity, statuses, old links |
| A2 | API | `562be44` | 18:00–18:45 | `FamilyCaseDataV1`: 14 tables + fixed-id seeds, lookups, address chain, money, housing, research, stored totals (F8) |
| A3 | API | `14904d7` | 18:46–19:15 | needs: tree, needs, lines, derived status, waiting, documents, health on every path (F4), lifecycle |
| A4 | API | `570c5ca` | 19:16–19:55 | `BuildingBlocks.Documents`, the PDF dossier, the export endpoint, `ExportNumberSeqV1`, Export permission (204) |
| A5 | API | `7f00945` | 19:56–20:15 | DOCX, the case-study form (filled + blank), sections, the production-image proof |
| W2 | web | `2dd8e80` | 20:16–20:40 | Settings (6 case lookups + needs tree), address block, money, housing, research, stat cards |
| W3 | web | `a5cd50c` | 20:40–21:55 | needs tab + drawer, waiting list + badge, list filters, audit trail with redaction |
| fix | API | `66d05db` | 21:30 | ERD rule 6: Deceased/Left people's lines and needs not counted in the totals (found in W3) |
| W4 | web | `aab088e` | 20:55–21:56 | the «تصدير» menu, catalog 204 |
| Z | both | (this commit) | 21:56– | regression, acceptance dry run, R1–R15, runbook, this report |

**RELEASE-1** = API `809361e` + web `f246246`. **RELEASE-2** = the PR heads.

## 2. What was built

- **Rename (RELEASE 1):** `ben."Families"` (the family) and `ben."Beneficiaries"` (the person), cross-module columns renamed
  in place in Finance, Inventory and Kitchen; aliases for one release; audit rows from before the release read under the
  new names. Registration of a family with its head (and more people) in one request and one form. A required, validated
  national id (date of birth, gender and age derived; passport / refugee card typed); family status Active · Waiting ·
  Suspended · Inactive, person status Active · Deceased · Left plus the person's own waiting flag.
- **Case study (RELEASE 2):** standard address (governorate → centre → village, 27 governorates with their national-id code),
  income and expense lines per person or for the family (optionally tied to a need line), housing, research — and the
  stored totals (members, income, expenses, net, per person, needs counts and costs) always recomputed under the family key.
- **Needs v2:** a three-level tree whose root carries the rules (for whom, sensitive, minimum age, social statuses); a need
  per (family, person, root) collecting its lines; line statuses with a waiting prompt that can move the person or the
  whole family to the waiting list; need documents through the attachment pipeline; the waiting list (three kinds) with a
  nav badge. Health data (the medical root and everything under it) only with `Members.Health`, on every path.
- **Export:** the family dossier (ten sections, any subset; section 5 only with Health) and the case-study form (filled or
  blank), each as PDF (QuestPDF) and Word (OpenXml) from ONE document model, with the Rowad logo, the organisation block and
  «سري · BEN · EXP · صفحة X من Y» on every page; each export numbered and audited.

## 3. Verification

### 3.1 Regression (Z, from a clean build; the API restarted from `66d05db`)

**API (`node scripts/kproof/proofs/run.mjs`, every runner, 2,344 s):** 521 proofs — 519 passed; `bs A1.3` fixed in the
proof (A4's Export) and **46/46** on the re-run; `fin11 8` is date-dependent (loans; RUN-STATE PRE-EXISTING). fc1 9/9, fc2
8/8, fc3 9/9, ex1 7/7, ex2 6/6, fam 36/36. Gates: build `-warnaserror`, format, resx (0 missing, six modules), ledgers,
no pending model changes.

**Web:** `ng lint` pass · `ng test` 531/531 · `ng build --configuration production` pass (pre-existing budget warnings) ·
hex / date / nameen gates 0 · e2e: fcw0 40/0, fcw1 46/0, fcw2 47/0, exw1 28/0, famw1 67/0, famw2 62/0, famw3 36/0, bsw1 15/0,
bsw2 22/0, bsw3 26/0, bsw4 12/0, bsw5a 23/0, bsw5b 31/0; w12 778 steps, 0 × 403, 0 GUIDs, 3 pre-existing failures; bsw0 1
pre-existing failure. Details: web PROGRESS `## W4`.

### 3.2 Data protection (every migration phase)

| Phase | Proof | Result |
|---|---|---|
| A1 `FamilyRenameV1` | `A1-snapshot.sql` before/after (count + md5 of every kept column); `A1-capture` / `A1-compare` EXCEPT both ways; Up/Down/Up on `ams_scratch` | identical; every EXCEPT 0; Up/Down/Up schemas identical; social status: copied / no-head / conflict counts quoted in PROGRESS `## A1` |
| A2 `FamilyCaseDataV1` | `A2-snapshot.sql`; `A2-capture` / `A2-compare`; Up/Down/Up; seed GUIDs identical after Up/Down/Up (F9) | identical; 0; identical; identical md5 |
| A4 `ExportNumberSeqV1` | snapshot; Up/Down/Up | identical |

No proof failed; the hard stop (procedure a–d) was never reached.

### 3.3 Acceptance dry run (plan §9, on dev, through the web) — `e2e/cloud/fcz.mjs`

**24 steps, 0 failures** on the sample family `BEN_0213` (screenshots `docs/proof-shots/Z-*.png`):

| §9 | Result |
|---|---|
| 1 | listed with its head, five people; kept data identical across the migrations (§3.2) |
| 2 | `fcw0` 40/0: one form, live identity, invalid id refused |
| 3 | address chain, housing, research «تستحق», net −500.00 / per person −100.00 (red) |
| 4 | medical need: 2nd line joins (`created=false`) + a report document; «زواج» excludes the married son and the 12-year-old with the reason; fridge → «انتظار» + «نقل الأسرة» → the family Waiting and listed; 2nd appliance line joins |
| 5 | no Health: no medical card / document / history text, no medical request, 0 × 403; the exported PDF without Health has no medical section or line (control: with Health it has both) |
| 6 | PDF 77,814 B, 4 pages, the logo on 4/4; Word 70,277 B; export numbers EXP-2026-000120/121 audited |
| 7 | Accountant and Storekeeper 0 × 403 (w12: every page, every role) |

### 3.4 Requirements check (ERD v4 §1, R1–R15)

| # | Requirement | Delivered by | Proof |
|---|---|---|---|
| R1 | the case-study form's information | A2 (address, money, housing, research), A3 (needs), A5 (the form) | fc2, fc3, ex2; fcw1; fcz §9.3 |
| R2 | no case-study record, no workflow | A2: `FamilyResearch` is information on the family (saving it changes no status) | fc2 2.5; fcw1 (research) |
| R3 | standard address: governorate, centre, village, detail | A2 lists + chain check; W2 address block | fc2 2.2/2.3; fcw0 (D6), fcw1; fcz §9.3 |
| R4 | each table explained | `docs/FAMILY-FINAL-ERD.md` §5 + the code comments; `docs/RENAME-IMPACT.md` | — (documentation) |
| R5 | income → IncomeType, outcome → ExpenseType, with the beneficiary id | A2 `FamilyIncomes` / `FamilyExpenses` (+ `BeneficiaryId`) | fc2 2.4; fcw1 |
| R6 | income/outcome tied to needs | A2 `NeedLineId` on both; A3 health on it | fc2, fc3 (restricted lines); fcw1 («مرتبط ببند احتياج») |
| R7 | a waiting status | A1 family Waiting + person `IsWaiting`; A3 line Waiting + the prompt + the waiting list | fc1, fc3; fcw0, fcw2; fcz §9.4 |
| R8 | family 1 → N beneficiaries with the relation | A1 | fc1; famw1–3 |
| R9 | a head column | A1 `IsHead`, one active head (unique index) | fc1; fam |
| R10 | the national id required → date of birth and age | A1 (rule 3), W1 live derivation | fc1; fcw0 |
| R11 | family-wide vs personal information (social status personal) | A1 (S1, F6 copy) + A2 stored totals | fc1 (moves); fc2 2.6/2.8 |
| R12 | family + first beneficiary in one request / form | A1 `POST /api/families {family, head, beneficiaries}`; W1 one form | fc1; fcw0 |
| R13 | a prototype in the design system | `FAMILY-PROTOTYPE-DS.html` (input); the screens follow its tabs | w12 (Arabic-only, axe), the sweeps |
| R14 | all the family information as PDF / Word with the logo | A4/A5 export; W4 menu | ex1, ex2; exw1; fcz §9.6 |
| R15 | needs: tree, needs collecting lines with costs, common columns, documents, medical as a sensitive root | A3; W2 tree; W3 tab | fc3; fcw1 (tree), fcw2; fcz §9.4 |

## 4. Decisions, deviations, blockers, skipped proofs

Recorded in full in `docs/RUN-STATE.md` (DECISIONS F1–F10 and the lookup / form / review-file notes; DEVIATIONS D-1 … D-13;
PRE-EXISTING). Z adds:

- **D-14 (Z, a fix):** ERD rule 6 was not applied by A2's totals (a Left / Deceased person's money lines and needs were
  counted). Fixed in `66d05db`; `fc2 2.8`.
- **D-15 (W3):** «قائمة الانتظار» is a tab of «الأسر والمستفيدون» (`/families?tab=waiting`), not a `/waiting-list` page —
  the web's IA rule (a new screen is a tab, never a new top-level route).
- **D-16 (W4):** the export format names are written «بي دي إف» / «وورد» so the Arabic-only rule holds without exceptions.
- **D-17 (W2):** the needs-tree settings card shows the rules and children but not «مستخدمة في بنود» (a usage count): the
  tree contract has no such field; deactivation is the safe action either way.
- **D-18 (W3):** a line's status is changed from a «الحالة» button opening the need drawer (the waiting prompt needs a
  reason and the two marks), not an inline select.
- **D-19 (FC-FIX-2):** reopening a closed line moves it into the person's open need of the same root when one exists.
- **D-20 (FC-FIX-2):** the case-data FKs stay RESTRICT (schema v5 says NO ACTION); the family delete removes its case data
  first, in order.
- **D-21 (FC-FIX-2):** list and family-page layout follow the hub IA rule, not the prototype pixel for pixel (recorded).
- **D-22 / D-23 (FC-FIX-2d):** `pg_trgm` and a new audit-log index were measured and not added - the planner keeps the 3 ms
  scan, and the existing index already serves every history branch (0.9 ms).
- **Blockers:** none. **Skipped proofs:** none — Docker ran in this environment (A5 built the image and exported six files
  inside the container); the runbook keeps the CI image build as a release check.

## 5. Open questions for the owner

1. **The address seed** (`docs/ADDRESS-SEED-PROPOSAL.csv`): approve the centres and villages, or enter them in Settings
   after RELEASE 2 (only the 27 governorates are seeded).
2. **`case-study-form.docx`** was not provided; the form follows ERD §2 and the prototype's «طباعة الاستمارة» tab (D-2).
   Send the real template if its wording or layout must match exactly.
3. **The aliases** (`/api/beneficiaries/*`, `/members`) are kept for one release: remove them in the release after RELEASE 2.
4. **Custom roles** that should export need `Inventory.Beneficiaries.Export` by hand (the seed grants it to the roles that
   already update families).

## 6. FC-FIX-1 — after the review (2026-11-02)

A review of the finished run found and this commit fixed: a deadlock between restructures and need/money writes (H1), a
medical line's note copied into the person / family waiting reason (H2), a medical document's attachment row in the
history (H3), a PDF 500 on an emoji or other unsupported character (H4), the household-size CHECK with no validator or
pre-check (M1), a need line added straight as Waiting (M2), a moved money line pointing into another family (M4), and the
web money total counting «لا تُحتسب» lines (M6), plus smaller items. Every API finding was proved failing on the unfixed
API first (`fcfix1`, 8/8 failed → 8/8 passed). M3 (counts reveal a hidden medical need) is kept by owner decision (D-9).
Before RELEASE 2 the runbook now also runs `tools/proofs/pre-release-2-checks.sql`. Details: PROGRESS `## FC-FIX-1`.

## 7. FC-FIX-2 — the final requirements review, domain Result, performance, quality (2026-11-02)

A last read-only review against the plan, ERD v4 (R1–R15), schema v5 and the prototype found real mismatches; the owner
decided three (reopen moves into the open need; a per-person `RegisteredOn`; add-as-Waiting restored). Five API commits and
two web commits, each built, gated and proved:

- **2a / 2b (requirements):** the family delete removes its case data first (it failed on RESTRICT FKs); a person with their
  own case data can't be deleted (409, not a raw FK error); reopening a line; add as Waiting with the prompt;
  `MonthlyIncome` follows the income lines; `Beneficiaries.RegisteredOn` (migration `FCFix2PersonRegisteredOn`, RELEASE 2);
  a need goes with its last line and documents; sensitive roots answer like unknown ones; web: the four-state status pill,
  guarded reads, the hidden-medical hint, the API's list filters and sorts, prototype labels. `fcfix2` 9/9 failed before,
  9/9 after.
- **2c (domain Result):** `Beneficiaries.Domain` has no throw left (46 converted, 13 new codes), guarded by
  `scripts/check-domain-throws.sh` in CI.
- **2d (performance):** families list 171 → 47 ms (whole list), totals recompute 18 → 13 commands, waiting list paged in SQL
  with a priority column; reads byte-identical (`fc2-capture`).
- **2e (quality):** one helper per repeated rule, dead code out, `Needs.cs` split (a pure move).

Regression on every API commit: fc1, fc2, fc3, ex1, ex2, fcfix1, fcfix2, fam, bs = 138/138. Web: lint, 531/531 unit tests,
production build, gates, fcw2 55/0. Details: PROGRESS `## FC-FIX-2a` … `## FC-FIX-2e` (both repos).

